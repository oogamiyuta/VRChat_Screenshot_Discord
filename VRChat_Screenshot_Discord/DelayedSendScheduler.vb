Imports System.IO
Imports Newtonsoft.Json

''' <summary>
''' キャンセル猶予付き遅延送信のスケジューラ (decision30)。
''' 検知した写真を即送らず、猶予秒数だけ待ってから送信する。
''' 猶予中はキャンセルできる (誤爆・撮り直し対策)。
''' 時計は呼び出し側から渡すので、セルフテストで決定的に検証できる。
''' </summary>
Public Class PendingSend
    Public Property Id As String = Guid.NewGuid().ToString("N")
    Public Property ImagePath As String = String.Empty
    Public Property ScheduledUtc As DateTime
    Public Property DueUtc As DateTime

    Public Function RemainingSeconds(nowUtc As DateTime) As Integer
        Return Math.Max(0, CInt(Math.Ceiling((DueUtc - nowUtc).TotalSeconds)))
    End Function
End Class

Public Class DelayedSendScheduler

    Private ReadOnly pending As New List(Of PendingSend)
    Private ReadOnly syncRoot As New Object()

    Public ReadOnly Property Count As Integer
        Get
            SyncLock syncRoot
                Return pending.Count
            End SyncLock
        End Get
    End Property

    Public Function Snapshot() As List(Of PendingSend)
        SyncLock syncRoot
            Return New List(Of PendingSend)(pending)
        End SyncLock
    End Function

    ''' <summary>遅延送信を予約する。同じ画像が予約済みなら既存を返す。</summary>
    Public Function Schedule(imagePath As String, delaySeconds As Integer,
                             Optional nowUtc As DateTime? = Nothing) As PendingSend
        Dim now As DateTime = If(nowUtc, DateTime.UtcNow)
        SyncLock syncRoot
            Dim existing = pending.FirstOrDefault(
                Function(p) String.Equals(p.ImagePath, imagePath, StringComparison.OrdinalIgnoreCase))
            If existing IsNot Nothing Then Return existing

            Dim item As New PendingSend With {
                .ImagePath = imagePath,
                .ScheduledUtc = now,
                .DueUtc = now.AddSeconds(Math.Max(0, delaySeconds))}
            pending.Add(item)
            Return item
        End SyncLock
    End Function

    Public Function Cancel(id As String) As Boolean
        SyncLock syncRoot
            Dim item = pending.FirstOrDefault(Function(p) p.Id = id)
            If item Is Nothing Then Return False
            pending.Remove(item)
            Return True
        End SyncLock
    End Function

    Public Function CancelAll() As Integer
        SyncLock syncRoot
            Dim count As Integer = pending.Count
            pending.Clear()
            Return count
        End SyncLock
    End Function

    ''' <summary>期限が来た予約を取り出す (取り出したものは一覧から消える)。</summary>
    Public Function TakeDue(nowUtc As DateTime) As List(Of PendingSend)
        SyncLock syncRoot
            Dim due = pending.Where(Function(p) p.DueUtc <= nowUtc).ToList()
            For Each item In due
                pending.Remove(item)
            Next
            Return due
        End SyncLock
    End Function

End Class

''' <summary>投稿先プロファイルの1行分。Webhook URL は DPAPI 暗号化して保存する。</summary>
Public Class SendProfileRow
    Public Property OnOff As Boolean
    Public Property ServerName As String = String.Empty
    Public Property WebhookUrlProtected As String = String.Empty

    <JsonIgnore>
    Public Property WebhookUrl As String
        Get
            Return WebhookSecretProtector.Unprotect(WebhookUrlProtected)
        End Get
        Set(value As String)
            WebhookUrlProtected = WebhookSecretProtector.Protect(If(value, String.Empty))
        End Set
    End Property
End Class

''' <summary>名前付き投稿先プロファイル (decision30)。</summary>
Public Class SendProfile
    Public Property Name As String = String.Empty
    Public Property Rows As New List(Of SendProfileRow)
End Class

''' <summary>
''' 投稿先プロファイルの保存・読み込み (SendProfiles.json)。
''' 旧形式 (WebhookUrl 平文フィールド) が混ざっていても読み込め、
''' 次回保存時に DPAPI 暗号化へ移行する。
''' </summary>
Public Class SendProfileStore

    Private ReadOnly filePath As String
    Private ReadOnly profiles As New List(Of SendProfile)

    ''' <summary>読み込み時に平文 URL が見つかり、暗号化移行が必要だったか。</summary>
    Public Property MigrationNeeded As Boolean = False

    Public Sub New(filePath As String)
        Me.filePath = filePath
    End Sub

    Public Function Snapshot() As List(Of SendProfile)
        Return New List(Of SendProfile)(profiles)
    End Function

    Public Function Find(name As String) As SendProfile
        Return profiles.FirstOrDefault(Function(p) p.Name = name)
    End Function

    Public Sub Load()
        profiles.Clear()
        MigrationNeeded = False
        Try
            If Not File.Exists(filePath) Then Return
            Dim json As String = File.ReadAllText(filePath)
            ' 旧形式の平文フィールド "WebhookUrl" を検知して移行対象にする
            If json.Contains("""WebhookUrl""") AndAlso Not json.Contains("WebhookUrlProtected") Then
                MigrationNeeded = True
            End If
            Dim loaded = JsonConvert.DeserializeObject(Of List(Of SendProfile))(json)
            If loaded IsNot Nothing Then
                profiles.AddRange(loaded)
            End If
            ' 暗号化されていない値が混ざっていたら移行対象
            For Each profile In profiles
                For Each row In profile.Rows
                    If Not String.IsNullOrEmpty(row.WebhookUrlProtected) AndAlso
                       Not WebhookSecretProtector.IsProtected(row.WebhookUrlProtected) Then
                        MigrationNeeded = True
                    End If
                Next
            Next
        Catch
            profiles.Clear()
        End Try
    End Sub

    Public Sub Save()
        Dim folder As String = Path.GetDirectoryName(filePath)
        If Not String.IsNullOrEmpty(folder) Then Directory.CreateDirectory(folder)
        ' 保存前に全行を暗号化状態へ揃える (平文移行)
        For Each profile In profiles
            For Each row In profile.Rows
                row.WebhookUrlProtected = WebhookSecretProtector.Protect(
                    WebhookSecretProtector.Unprotect(row.WebhookUrlProtected))
            Next
        Next
        Dim tempPath As String = filePath & ".tmp"
        File.WriteAllText(tempPath, JsonConvert.SerializeObject(profiles, Formatting.Indented))
        If File.Exists(filePath) Then
            File.Replace(tempPath, filePath, Nothing)
        Else
            File.Move(tempPath, filePath)
        End If
        MigrationNeeded = False
    End Sub

    Public Sub Upsert(profile As SendProfile)
        Dim existing = Find(profile.Name)
        If existing IsNot Nothing Then
            existing.Rows = profile.Rows
        Else
            profiles.Add(profile)
        End If
        Save()
    End Sub

    Public Function Delete(name As String) As Boolean
        Dim existing = Find(name)
        If existing Is Nothing Then Return False
        profiles.Remove(existing)
        Save()
        Return True
    End Function

End Class
