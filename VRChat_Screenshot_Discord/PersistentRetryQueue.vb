Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports Newtonsoft.Json

''' <summary>
''' 永続リトライキュー (decision15)。
''' 送信に失敗した写真を JSON ファイルへ保存し、アプリ再起動後も残す。
''' 自動再送は SendFailureKind.Retryable (未投稿が確実な失敗) のみ。
''' NeedsConfirmation (5xx/タイムアウト等、投稿済みの可能性あり) と
''' Permanent (4xx) は自動再送せず、手動再送に委ねる (二重投稿対策)。
''' Webhook URL は DPAPI 暗号化して保存する (平文をファイルに残さない)。
''' </summary>
Public Class RetryQueueItem
    Public Property Id As String = Guid.NewGuid().ToString("N")
    Public Property ImagePath As String = String.Empty
    Public Property WorldName As String = String.Empty
    Public Property ServerName As String = String.Empty
    ''' <summary>DPAPI 暗号化済み Webhook URL。</summary>
    Public Property WebhookUrlProtected As String = String.Empty
    Public Property Kind As SendFailureKind = SendFailureKind.NeedsConfirmation
    Public Property Attempts As Integer = 0
    Public Property CreatedUtc As DateTime = DateTime.UtcNow
    Public Property NextAttemptUtc As DateTime = DateTime.UtcNow
    Public Property LastError As String = String.Empty
    Public Property DedupKey As String = String.Empty
    ''' <summary>
    ''' 送信中クレームの開始時刻 (UTC)。送信前に永続化し、送信完了で消す。
    ''' クレームが残ったまま次回起動した場合は「送信中に終了し、投稿されたか
    ''' 不明」として NeedsConfirmation へ落とし、自動再送しない (二重投稿防止)。
    ''' </summary>
    Public Property InFlightSinceUtc As DateTime? = Nothing
    ''' <summary>
    ''' ルーティング保留 (Codexレビュー指摘対応): 撮影時にワールド名が
    ''' 未解決だったため、送信先を決めずに保留した項目。Webhook は保持せず、
    ''' 再送時にワールド名を解決できた場合に限りルール評価で送信先を決める。
    ''' 解決できない場合は送信せず保留のまま残し、手動確認に委ねる。
    ''' </summary>
    Public Property RoutingPending As Boolean = False
    ''' <summary>撮影時点のロケーション文字列 (ルーティング文脈)。</summary>
    Public Property LocationString As String = String.Empty
    ''' <summary>撮影時点のインスタンス種別名 (ルーティング文脈)。</summary>
    Public Property InstanceTypeName As String = String.Empty

    <JsonIgnore>
    Public ReadOnly Property WebhookUrl As String
        Get
            Return WebhookSecretProtector.Unprotect(WebhookUrlProtected)
        End Get
    End Property

    ''' <summary>自動再送の対象か (期限到来は呼び出し側で判定)。</summary>
    <JsonIgnore>
    Public ReadOnly Property IsAutoRetryable As Boolean
        Get
            Return Kind = SendFailureKind.Retryable
        End Get
    End Property
End Class

Public Class PersistentRetryQueue

    Public Const MaxAutoAttempts As Integer = 10

    Private ReadOnly filePath As String
    Private ReadOnly items As New List(Of RetryQueueItem)
    Private ReadOnly syncRoot As New Object()

    Public Sub New(filePath As String)
        Me.filePath = filePath
    End Sub

    Public ReadOnly Property Count As Integer
        Get
            SyncLock syncRoot
                Return items.Count
            End SyncLock
        End Get
    End Property

    Public Function Snapshot() As List(Of RetryQueueItem)
        SyncLock syncRoot
            Return New List(Of RetryQueueItem)(items)
        End SyncLock
    End Function

    Public Sub Load()
        SyncLock syncRoot
            items.Clear()
            Try
                If File.Exists(filePath) Then
                    Dim loaded = JsonConvert.DeserializeObject(Of List(Of RetryQueueItem))(File.ReadAllText(filePath))
                    If loaded IsNot Nothing Then
                        items.AddRange(loaded)
                    End If
                End If
            Catch
                ' 壊れたキューファイルで起動を止めない。空として扱うが、
                ' 次回保存で上書き消失しないよう元ファイルを退避しておく。
                SettingsFileGuard.BackupCorruptFile(filePath)
                items.Clear()
            End Try

            ' 送信中クレームが残っている項目は、前回送信中に終了したもの。
            ' 投稿されたか不明なので自動再送せず、要確認へ落とす。
            Dim interrupted As Boolean = False
            For Each item In items
                If item.InFlightSinceUtc.HasValue Then
                    item.InFlightSinceUtc = Nothing
                    item.Kind = SendFailureKind.NeedsConfirmation
                    item.LastError = "InterruptedDuringSend"
                    interrupted = True
                End If
            Next
            If interrupted Then Save()
        End SyncLock
    End Sub

    ''' <summary>一時ファイルへ書いてから置換する (書き込み途中の破損を避ける)。</summary>
    Public Sub Save()
        SyncLock syncRoot
            SettingsFileGuard.WriteAllTextAtomic(
                filePath, JsonConvert.SerializeObject(items, Formatting.Indented))
        End SyncLock
    End Sub

    ''' <summary>
    ''' 失敗をキューへ入れる。同じ写真×同じ送信先が既にあれば二重に入れず、
    ''' 既存項目を返す (二重投稿・キュー肥大の防止)。
    ''' </summary>
    Public Function Enqueue(imagePath As String, worldName As String, serverName As String,
                            webhookUrl As String, result As SendResult,
                            Optional nowUtc As DateTime? = Nothing,
                            Optional locationString As String = "",
                            Optional instanceTypeName As String = "") As RetryQueueItem
        Dim now As DateTime = If(nowUtc, DateTime.UtcNow)
        Dim key As String = BuildDedupKey(imagePath, webhookUrl)
        SyncLock syncRoot
            Dim existing = items.FirstOrDefault(Function(i) i.DedupKey = key)
            If existing IsNot Nothing Then
                ' 既存項目がある状態で再び失敗した場合、分類を安全側へ寄せる。
                ' 特に「自動再送可」だった項目が結果不明 (要確認) で失敗したら、
                ' 投稿済みの可能性があるため自動再送を止める。
                If existing.Kind = SendFailureKind.Retryable AndAlso
                   result.Kind <> SendFailureKind.Retryable Then
                    existing.Kind = result.Kind
                End If
                If String.IsNullOrEmpty(existing.WorldName) AndAlso
                   Not String.IsNullOrEmpty(worldName) Then
                    existing.WorldName = worldName
                End If
                If String.IsNullOrEmpty(existing.LocationString) AndAlso
                   Not String.IsNullOrEmpty(locationString) Then
                    existing.LocationString = locationString
                End If
                If String.IsNullOrEmpty(existing.InstanceTypeName) AndAlso
                   Not String.IsNullOrEmpty(instanceTypeName) Then
                    existing.InstanceTypeName = instanceTypeName
                End If
                existing.LastError = If(result.Message, String.Empty)
                Save()
                Return existing
            End If

            Dim item As New RetryQueueItem With {
                .ImagePath = imagePath,
                .WorldName = If(worldName, String.Empty),
                .ServerName = If(serverName, String.Empty),
                .WebhookUrlProtected = WebhookSecretProtector.Protect(webhookUrl),
                .Kind = result.Kind,
                .Attempts = 0,
                .CreatedUtc = now,
                .NextAttemptUtc = now.Add(BackoffDelay(0)),
                .LastError = If(result.Message, String.Empty),
                .DedupKey = key,
                .LocationString = If(locationString, String.Empty),
                .InstanceTypeName = If(instanceTypeName, String.Empty)
            }
            items.Add(item)
            Save()
            Return item
        End SyncLock
    End Function

    ''' <summary>
    ''' ワールド名未解決の写真を「ルーティング保留」として1件だけ入れる。
    ''' 送信先・Webhook は保持しない (未評価のまま全送信先へ送らないため)。
    ''' 同じ写真の保留が既にあれば二重に入れない。分類は NeedsConfirmation
    ''' (自動再送対象外) とし、再送は手動確認経由でのみ行う。
    ''' </summary>
    Public Function EnqueueRoutingPending(imagePath As String, result As SendResult,
                                          Optional locationString As String = "",
                                          Optional instanceTypeName As String = "",
                                          Optional nowUtc As DateTime? = Nothing) As RetryQueueItem
        Dim now As DateTime = If(nowUtc, DateTime.UtcNow)
        Dim key As String = BuildDedupKey(imagePath, "routing-pending")
        SyncLock syncRoot
            Dim existing = items.FirstOrDefault(Function(i) i.DedupKey = key)
            If existing IsNot Nothing Then Return existing
            Dim item As New RetryQueueItem With {
                .ImagePath = imagePath,
                .WorldName = String.Empty,
                .ServerName = String.Empty,
                .WebhookUrlProtected = String.Empty,
                .Kind = SendFailureKind.NeedsConfirmation,
                .Attempts = 0,
                .CreatedUtc = now,
                .NextAttemptUtc = now,
                .LastError = If(result.Message, String.Empty),
                .DedupKey = key,
                .RoutingPending = True,
                .LocationString = If(locationString, String.Empty),
                .InstanceTypeName = If(instanceTypeName, String.Empty)
            }
            items.Add(item)
            Save()
            Return item
        End SyncLock
    End Function

    ''' <summary>自動再送の期限が来ている項目 (送信中クレーム済みは除く)。</summary>
    Public Function DueItems(nowUtc As DateTime) As List(Of RetryQueueItem)
        SyncLock syncRoot
            Return items.Where(Function(i) i.IsAutoRetryable AndAlso
                                           Not i.InFlightSinceUtc.HasValue AndAlso
                                           i.NextAttemptUtc <= nowUtc).ToList()
        End SyncLock
    End Function

    ''' <summary>
    ''' 項目を「送信中」としてクレームし、送信前に永続化する。
    ''' 既にクレーム済み (手動/自動再送が競合した等) なら False を返し、
    ''' 呼び出し側は送信しないこと (二重投稿防止)。
    ''' </summary>
    Public Function TryClaim(item As RetryQueueItem,
                             Optional nowUtc As DateTime? = Nothing) As Boolean
        SyncLock syncRoot
            If Not items.Contains(item) OrElse item.InFlightSinceUtc.HasValue Then
                Return False
            End If
            item.InFlightSinceUtc = If(nowUtc, DateTime.UtcNow)
            Save()
            Return True
        End SyncLock
    End Function

    ''' <summary>
    ''' キュー外の送信 (通常検知・連写等) が成功したときに、同じ写真×同じ
    ''' 送信先の残留項目を取り除く。残しておくと後で再送され二重投稿になる。
    ''' 取り除いた件数を返す。
    ''' </summary>
    Public Function RemoveSent(imagePaths As IEnumerable(Of String),
                               webhookUrl As String) As Integer
        If imagePaths Is Nothing OrElse String.IsNullOrEmpty(webhookUrl) Then Return 0
        Dim keys As New HashSet(Of String)(
            imagePaths.Select(Function(p) BuildDedupKey(p, webhookUrl)))
        SyncLock syncRoot
            Dim removed As Integer = items.RemoveAll(
                Function(i) keys.Contains(i.DedupKey))
            If removed > 0 Then Save()
            Return removed
        End SyncLock
    End Function

    Public Sub MarkSuccess(item As RetryQueueItem)
        SyncLock syncRoot
            item.InFlightSinceUtc = Nothing
            items.Remove(item)
            Save()
        End SyncLock
    End Sub

    ''' <summary>
    ''' 再送失敗を記録する。試行回数が上限に達したら自動再送を止め、
    ''' NeedsConfirmation へ落として手動再送に委ねる。
    ''' </summary>
    Public Sub MarkFailure(item As RetryQueueItem, result As SendResult,
                           Optional nowUtc As DateTime? = Nothing)
        Dim now As DateTime = If(nowUtc, DateTime.UtcNow)
        SyncLock syncRoot
            item.InFlightSinceUtc = Nothing
            item.Attempts += 1
            item.LastError = If(result.Message, String.Empty)
            If result.Kind = SendFailureKind.Retryable AndAlso item.Attempts < MaxAutoAttempts Then
                item.Kind = SendFailureKind.Retryable
                item.NextAttemptUtc = now.Add(BackoffDelay(item.Attempts))
            ElseIf result.Kind = SendFailureKind.Permanent Then
                item.Kind = SendFailureKind.Permanent
            Else
                item.Kind = SendFailureKind.NeedsConfirmation
            End If
            Save()
        End SyncLock
    End Sub

    Public Sub Remove(item As RetryQueueItem)
        SyncLock syncRoot
            items.Remove(item)
            Save()
        End SyncLock
    End Sub

    Public Sub Clear()
        SyncLock syncRoot
            items.Clear()
            Save()
        End SyncLock
    End Sub

    ''' <summary>自動再送の間隔 (試行回数に応じたバックオフ)。</summary>
    Public Shared Function BackoffDelay(attempts As Integer) As TimeSpan
        Select Case attempts
            Case Is <= 0 : Return TimeSpan.FromMinutes(1)
            Case 1 : Return TimeSpan.FromMinutes(5)
            Case 2 : Return TimeSpan.FromMinutes(15)
            Case 3 : Return TimeSpan.FromMinutes(30)
            Case Else : Return TimeSpan.FromMinutes(60)
        End Select
    End Function

    ''' <summary>
    ''' 重複排除キー: 画像パス + サイズ + 更新時刻 + 送信先ハッシュ。
    ''' 同じ写真を同じ送信先へ二重にキューしないためのもの。
    ''' </summary>
    Public Shared Function BuildDedupKey(imagePath As String, webhookUrl As String) As String
        Dim size As Long = 0
        Dim mtimeTicks As Long = 0
        Try
            Dim info As New FileInfo(imagePath)
            If info.Exists Then
                size = info.Length
                mtimeTicks = info.LastWriteTimeUtc.Ticks
            End If
        Catch
        End Try
        Dim material As String = imagePath & "|" & size & "|" & mtimeTicks & "|" &
                                 WebhookSecretProtector.IdentityHash(webhookUrl)
        Return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material))).ToLowerInvariant()
    End Function

End Class
