Imports System.IO
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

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
    ''' <summary>
    ''' 撮影時点 (予約時点) のルーティング文脈 (Codexレビュー指摘対応)。
    ''' 遅延後に「現在の」ワールド/インスタンスで振り分けると、撮影時と別の
    ''' インスタンスのルールが適用されうるため、予約時に保持し送信時は
    ''' この文脈で送信先を選ぶ。
    ''' </summary>
    Public Property WorldName As String = String.Empty
    Public Property LocationString As String = String.Empty
    Public Property InstanceType As VrChatInstanceType = VrChatInstanceType.Unknown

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
                             Optional nowUtc As DateTime? = Nothing,
                             Optional worldName As String = "",
                             Optional locationString As String = "",
                             Optional instanceType As VrChatInstanceType = VrChatInstanceType.Unknown) As PendingSend
        Dim now As DateTime = If(nowUtc, DateTime.UtcNow)
        SyncLock syncRoot
            Dim existing = pending.FirstOrDefault(
                Function(p) String.Equals(p.ImagePath, imagePath, StringComparison.OrdinalIgnoreCase))
            If existing IsNot Nothing Then Return existing

            Dim item As New PendingSend With {
                .ImagePath = imagePath,
                .ScheduledUtc = now,
                .DueUtc = now.AddSeconds(Math.Max(0, delaySeconds)),
                .WorldName = If(worldName, String.Empty),
                .LocationString = If(locationString, String.Empty),
                .InstanceType = instanceType}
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
            If String.IsNullOrWhiteSpace(json) Then Return
            ' 旧形式 (平文 "WebhookUrl" フィールド) も行単位で拾う。
            ' 以前はファイル全体に WebhookUrlProtected が含まれると移行検知を
            ' すり抜け、さらに平文フィールド自体が読み捨てられて値が消えていた。
            Dim array = JArray.Parse(json)
            For Each item In array.OfType(Of JObject)()
                Dim profile As New SendProfile With {
                    .Name = GetJsonString(item, "Name")}
                Dim rows = TryCast(item("Rows"), JArray)
                If rows IsNot Nothing Then
                    For Each rowObj In rows.OfType(Of JObject)()
                        Dim row As New SendProfileRow With {
                            .OnOff = GetJsonBoolean(rowObj, "OnOff"),
                            .ServerName = GetJsonString(rowObj, "ServerName")}
                        Dim protectedValue As String = GetJsonString(rowObj, "WebhookUrlProtected")
                        Dim legacyValue As String = GetJsonString(rowObj, "WebhookUrl")
                        If Not String.IsNullOrEmpty(protectedValue) Then
                            row.WebhookUrlProtected = protectedValue
                            If Not WebhookSecretProtector.IsProtected(protectedValue) Then
                                ' 暗号化フィールドに平文が入っている旧形式
                                MigrationNeeded = True
                            End If
                        ElseIf Not String.IsNullOrEmpty(legacyValue) Then
                            row.WebhookUrlProtected = legacyValue
                            If Not WebhookSecretProtector.IsProtected(legacyValue) Then
                                MigrationNeeded = True
                            End If
                        End If
                        profile.Rows.Add(row)
                    Next
                End If
                profiles.Add(profile)
            Next
        Catch
            ' 破損時は退避してから空として扱う (次回保存での上書き消失防止)
            SettingsFileGuard.BackupCorruptFile(filePath)
            profiles.Clear()
        End Try
    End Sub

    Private Shared Function GetJsonString(obj As JObject, key As String) As String
        Dim token = obj(key)
        If token Is Nothing OrElse token.Type = JTokenType.Null Then Return String.Empty
        Return token.ToString()
    End Function

    Private Shared Function GetJsonBoolean(obj As JObject, key As String) As Boolean
        Dim token = obj(key)
        If token Is Nothing Then Return False
        Dim value As Boolean
        Return Boolean.TryParse(token.ToString(), value) AndAlso value
    End Function

    Public Sub Save()
        ' 保存前に全行を暗号化状態へ揃える (平文移行)。
        ' ただし復号できない暗号文は空文字へ潰さず、そのまま保持する
        ' (別ユーザー/別PCで開いただけで設定が消えるのを防ぐ)。
        For Each profile In profiles
            For Each row In profile.Rows
                If Not WebhookSecretProtector.IsUndecryptable(row.WebhookUrlProtected) Then
                    row.WebhookUrlProtected = WebhookSecretProtector.Protect(
                        WebhookSecretProtector.Unprotect(row.WebhookUrlProtected))
                End If
            Next
        Next
        SettingsFileGuard.WriteAllTextAtomic(
            filePath, JsonConvert.SerializeObject(profiles, Formatting.Indented))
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
