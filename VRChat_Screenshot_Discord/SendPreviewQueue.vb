Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Linq

''' <summary>送信前の確認方法 (hub483)。設定で切り替える。</summary>
Public Enum SendConfirmationMode
    ''' <summary>従来通り、撮影したら自動で送信する。</summary>
    AutoSend = 0
    ''' <summary>送信前にプレビューで確認してから送信する。</summary>
    ConfirmBeforeSend = 1
End Enum

''' <summary>プレビュー対象1件の状態 (hub483)。</summary>
Public Enum SendPreviewItemStatus
    ''' <summary>確認待ち (まだ判断していない)。</summary>
    Pending = 0
    ''' <summary>一時保留 (今は送らない。後で判断する)。</summary>
    Held = 1
    ''' <summary>送信対象から除外 (送らない)。</summary>
    Excluded = 2
    ''' <summary>送信承認済み。</summary>
    Approved = 3
End Enum

''' <summary>
''' 送信前プレビューの1件 (hub483)。
''' 画像パスとワールド名と撮影時刻だけを持ち、Webhook URL 等の
''' 秘密情報は保持しない。
''' </summary>
Public Class SendPreviewItem
    Public Property Id As String = Guid.NewGuid().ToString("N")
    Public Property ImagePath As String = String.Empty
    Public Property WorldName As String = String.Empty
    ''' <summary>撮影時点のロケーション文字列 (wrld_...:...) (hub483)。</summary>
    Public Property LocationString As String = String.Empty
    ''' <summary>撮影時点のインスタンス種別名 (VrChatInstanceType の名前) (hub483)。</summary>
    Public Property InstanceTypeName As String = String.Empty
    Public Property CapturedAt As DateTime = DateTime.Now
    Public Property Status As SendPreviewItemStatus = SendPreviewItemStatus.Pending

    ''' <summary>一覧表示用 (ファイル名 + ワールド名 + 状態)。秘密情報は含めない。</summary>
    Public ReadOnly Property DisplayText As String
        Get
            Dim fileName = If(String.IsNullOrEmpty(ImagePath), "(画像なし)",
                              IO.Path.GetFileName(ImagePath))
            Dim statusText As String
            Select Case Status
                Case SendPreviewItemStatus.Held : statusText = "保留"
                Case SendPreviewItemStatus.Excluded : statusText = "除外"
                Case SendPreviewItemStatus.Approved : statusText = "送信OK"
                Case Else : statusText = "確認待ち"
            End Select
            Return CapturedAt.ToString("HH:mm:ss") & "  " & fileName &
                   "  [" & If(String.IsNullOrWhiteSpace(WorldName), "ワールド名不明", WorldName) & "]" &
                   "  (" & statusText & ")"
        End Get
    End Property
End Class

''' <summary>
''' 送信前プレビューと一時保留の管理 (hub483)。
''' 撮影された画像と取得したワールド名を送信前に一覧で確認し、
''' 保留・除外・承認を行うための土台ロジック (UI から分離)。
''' 送信処理の直前では RequiresConfirmation で分岐し、確認モードでは
''' GetSendableItems (承認済みのみ) を送信対象にする想定。
''' ワールド名の取得遅れでずれた画像や撮り間違いを、公開チャンネルへ
''' そのまま送る事故を防ぐことが目的。
''' </summary>
Public Class SendPreviewQueue
    Private ReadOnly _items As New List(Of SendPreviewItem)()
    Private ReadOnly _sync As New Object()

    ''' <summary>現在の確認モード。既定は従来通り自動送信。</summary>
    Public Property Mode As SendConfirmationMode = SendConfirmationMode.AutoSend

    ''' <summary>確認モードかどうか (送信前にプレビューを挟む必要があるか)。</summary>
    Public ReadOnly Property RequiresConfirmation As Boolean
        Get
            Return Mode = SendConfirmationMode.ConfirmBeforeSend
        End Get
    End Property

    Public ReadOnly Property Count As Integer
        Get
            SyncLock _sync
                Return _items.Count
            End SyncLock
        End Get
    End Property

    ''' <summary>全件のスナップショット (表示順 = 追加順)。</summary>
    Public Function SnapshotItems() As List(Of SendPreviewItem)
        SyncLock _sync
            Return New List(Of SendPreviewItem)(_items)
        End SyncLock
    End Function

    ''' <summary>プレビュー対象を1件追加する。</summary>
    Public Function Add(imagePath As String, worldName As String,
                        Optional capturedAt As DateTime? = Nothing,
                        Optional locationString As String = "",
                        Optional instanceTypeName As String = "") As SendPreviewItem
        Try
            Dim item As New SendPreviewItem With {
                .ImagePath = If(imagePath, String.Empty),
                .WorldName = If(worldName, String.Empty),
                .LocationString = If(locationString, String.Empty),
                .InstanceTypeName = If(instanceTypeName, String.Empty),
                .CapturedAt = If(capturedAt.HasValue, capturedAt.Value, DateTime.Now),
                .Status = SendPreviewItemStatus.Pending}
            SyncLock _sync
                _items.Add(item)
            End SyncLock
            Return item
        Catch ex As Exception
            Trace.WriteLine("SendPreviewQueue.Add failed: " & ex.Message)
            Throw
        End Try
    End Function

    Public Function Find(id As String) As SendPreviewItem
        SyncLock _sync
            Return _items.FirstOrDefault(Function(i) i.Id = id)
        End SyncLock
    End Function

    ''' <summary>一時保留にする (今は送らない)。</summary>
    Public Function Hold(id As String) As Boolean
        Return SetStatus(id, SendPreviewItemStatus.Held, allowFromExcluded:=False)
    End Function

    ''' <summary>保留を解除して確認待ちへ戻す。</summary>
    Public Function Release(id As String) As Boolean
        Try
            Dim item = Find(id)
            If item Is Nothing OrElse item.Status <> SendPreviewItemStatus.Held Then Return False
            item.Status = SendPreviewItemStatus.Pending
            Return True
        Catch ex As Exception
            Trace.WriteLine("SendPreviewQueue.Release failed: " & ex.Message)
            Throw
        End Try
    End Function

    ''' <summary>送信対象から除外する。</summary>
    Public Function Exclude(id As String) As Boolean
        Return SetStatus(id, SendPreviewItemStatus.Excluded, allowFromExcluded:=True)
    End Function

    ''' <summary>送信を承認する。除外済みのものは承認できない。</summary>
    Public Function Approve(id As String) As Boolean
        Return SetStatus(id, SendPreviewItemStatus.Approved, allowFromExcluded:=False)
    End Function

    Private Function SetStatus(id As String, status As SendPreviewItemStatus,
                               allowFromExcluded As Boolean) As Boolean
        Try
            Dim item = Find(id)
            If item Is Nothing Then Return False
            If item.Status = SendPreviewItemStatus.Excluded AndAlso Not allowFromExcluded Then
                Return False
            End If
            item.Status = status
            Return True
        Catch ex As Exception
            Trace.WriteLine("SendPreviewQueue.SetStatus failed: " & ex.Message)
            Throw
        End Try
    End Function

    ''' <summary>
    ''' いま送信してよい項目を返す。
    ''' 自動送信モード: 保留と除外以外 (確認待ち・承認済み)。
    ''' 確認モード: 承認済みのみ (保留・除外・確認待ちは送らない)。
    ''' </summary>
    Public Function GetSendableItems() As List(Of SendPreviewItem)
        SyncLock _sync
            If RequiresConfirmation Then
                Return _items.Where(Function(i) i.Status = SendPreviewItemStatus.Approved).ToList()
            End If
            Return _items.Where(Function(i) i.Status = SendPreviewItemStatus.Pending OrElse
                                            i.Status = SendPreviewItemStatus.Approved).ToList()
        End SyncLock
    End Function

    ''' <summary>状態別の件数。</summary>
    Public Function CountByStatus(status As SendPreviewItemStatus) As Integer
        SyncLock _sync
            Return _items.Where(Function(i) i.Status = status).Count()
        End SyncLock
    End Function

    ''' <summary>送信済みの項目を取り除く。</summary>
    Public Sub RemoveRange(sent As IEnumerable(Of SendPreviewItem))
        If sent Is Nothing Then Return
        Try
            SyncLock _sync
                For Each item In sent.ToList()
                    _items.Remove(item)
                Next
            End SyncLock
        Catch ex As Exception
            Trace.WriteLine("SendPreviewQueue.RemoveRange failed: " & ex.Message)
            Throw
        End Try
    End Sub

    ''' <summary>全件を消去する。</summary>
    Public Sub Clear()
        SyncLock _sync
            _items.Clear()
        End SyncLock
    End Sub
End Class
