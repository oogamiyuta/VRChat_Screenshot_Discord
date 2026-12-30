Imports System.IO
Imports System.Security.Cryptography

''' <summary>
''' 送信済み台帳 (hub343)。
''' Discord へ送信成功した画像ファイルの SHA-256 ハッシュと送信時刻を
''' ローカル台帳ファイル (TSV) へ追記し、アプリ再起動や監視再開の後に
''' 同じ内容のファイルが再検出されても二重投稿しないための仕組み。
''' 判定はファイル内容のハッシュで行うため、別名で保存し直された同一画像も
''' 重複として検出できる。台帳への記録は冪等 (同じハッシュは1回だけ)。
''' </summary>
Public Class SentLedgerEntry
    Public Property FileHash As String = String.Empty
    Public Property FileName As String = String.Empty
    Public Property ServerName As String = String.Empty
    Public Property SentUtc As DateTime = DateTime.UtcNow
End Class

Public Class SentLedger

    Private ReadOnly filePath As String
    Private ReadOnly entries As New List(Of SentLedgerEntry)
    Private ReadOnly hashSet As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly syncRoot As New Object()
    Private loaded As Boolean = False

    Public Sub New(filePath As String)
        Me.filePath = filePath
    End Sub

    Public ReadOnly Property Count As Integer
        Get
            SyncLock syncRoot
                EnsureLoaded()
                Return entries.Count
            End SyncLock
        End Get
    End Property

    Public Sub Load()
        SyncLock syncRoot
            LoadCore()
        End SyncLock
    End Sub

    Private Sub EnsureLoaded()
        If Not loaded Then LoadCore()
    End Sub

    Private Sub LoadCore()
        entries.Clear()
        hashSet.Clear()
        loaded = True
        Try
            If Not File.Exists(filePath) Then Return
            For Each line In File.ReadAllLines(filePath)
                Dim entry = ParseLine(line)
                If entry IsNot Nothing AndAlso hashSet.Add(entry.FileHash) Then
                    entries.Add(entry)
                End If
            Next
        Catch
            ' 壊れた台帳で起動を止めない。読めた分だけで判定する
        End Try
    End Sub

    ''' <summary>TSV 1行をエントリへ変換する。形式が違う行は Nothing。</summary>
    Public Shared Function ParseLine(line As String) As SentLedgerEntry
        If String.IsNullOrWhiteSpace(line) Then Return Nothing
        Dim parts = line.Split(ControlChars.Tab)
        If parts.Length < 2 Then Return Nothing
        Dim hash As String = parts(0).Trim()
        If hash.Length <> 64 Then Return Nothing
        Dim sentUtc As DateTime
        If Not DateTime.TryParse(parts(1).Trim(), Globalization.CultureInfo.InvariantCulture,
                                 Globalization.DateTimeStyles.RoundtripKind, sentUtc) Then
            sentUtc = DateTime.MinValue
        End If
        Return New SentLedgerEntry With {
            .FileHash = hash,
            .SentUtc = sentUtc,
            .FileName = If(parts.Length > 2, parts(2), String.Empty),
            .ServerName = If(parts.Length > 3, parts(3), String.Empty)}
    End Function

    ''' <summary>ファイル内容の SHA-256 ハッシュ (16進小文字)。</summary>
    Public Shared Function ComputeFileHash(imagePath As String) As String
        Using stream As New FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
            Return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()
        End Using
    End Function

    ''' <summary>ハッシュが台帳に既にあるか。</summary>
    Public Function ContainsHash(fileHash As String) As Boolean
        If String.IsNullOrEmpty(fileHash) Then Return False
        SyncLock syncRoot
            EnsureLoaded()
            Return hashSet.Contains(fileHash)
        End SyncLock
    End Function

    ''' <summary>このファイル (内容) が送信済みか。ファイルが無ければ False。</summary>
    Public Function IsAlreadySent(imagePath As String) As Boolean
        If String.IsNullOrEmpty(imagePath) OrElse Not File.Exists(imagePath) Then Return False
        Try
            Return ContainsHash(ComputeFileHash(imagePath))
        Catch
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 送信成功を台帳へ追記する。同じハッシュが既にあれば追記しない (冪等)。
    ''' 追記した場合は True を返す。
    ''' </summary>
    Public Function RecordSent(imagePath As String, serverName As String,
                               Optional sentUtc As DateTime? = Nothing) As Boolean
        If String.IsNullOrEmpty(imagePath) OrElse Not File.Exists(imagePath) Then Return False
        Dim hash As String
        Try
            hash = ComputeFileHash(imagePath)
        Catch
            Return False
        End Try
        Dim whenUtc As DateTime = If(sentUtc, DateTime.UtcNow)
        SyncLock syncRoot
            EnsureLoaded()
            If hashSet.Contains(hash) Then Return False
            Dim entry As New SentLedgerEntry With {
                .FileHash = hash,
                .SentUtc = whenUtc,
                .FileName = Path.GetFileName(imagePath),
                .ServerName = If(serverName, String.Empty)}
            Dim dir As String = Path.GetDirectoryName(filePath)
            If Not String.IsNullOrEmpty(dir) Then Directory.CreateDirectory(dir)
            File.AppendAllText(filePath, FormatLine(entry) & Environment.NewLine)
            hashSet.Add(hash)
            entries.Add(entry)
            Return True
        End SyncLock
    End Function

    ''' <summary>エントリを台帳の TSV 1行へ整形する。</summary>
    Public Shared Function FormatLine(entry As SentLedgerEntry) As String
        Return entry.FileHash & ControlChars.Tab &
               entry.SentUtc.ToString("o", Globalization.CultureInfo.InvariantCulture) & ControlChars.Tab &
               Sanitize(entry.FileName) & ControlChars.Tab & Sanitize(entry.ServerName)
    End Function

    Private Shared Function Sanitize(value As String) As String
        If String.IsNullOrEmpty(value) Then Return String.Empty
        Return value.Replace(ControlChars.Tab, " "c).Replace(ControlChars.Cr, " "c).Replace(ControlChars.Lf, " "c)
    End Function

    Public Function Snapshot() As List(Of SentLedgerEntry)
        SyncLock syncRoot
            EnsureLoaded()
            Return New List(Of SentLedgerEntry)(entries)
        End SyncLock
    End Function

End Class
