Imports System.IO
Imports System.Net.Http
Imports System.Text.RegularExpressions
Imports System.Threading.Tasks

''' <summary>
''' 自己診断 (hub task 309): スクリーンショット保存先・VRChatログ・Webhook接続を
''' 一括点検し、合格/警告/失敗と日本語の原因を返す純ロジック。
''' Webhook の到達確認は GET (投稿しない) で行い、実送信はしない。
''' 診断結果の表示言語は要件どおり日本語固定。
''' </summary>
Public Enum DiagnosisLevel
    Pass
    Warning
    Fail
End Enum

Public Class DiagnosisItem
    Public Property Name As String = String.Empty
    Public Property Level As DiagnosisLevel = DiagnosisLevel.Pass
    Public Property Message As String = String.Empty

    Public ReadOnly Property LevelText As String
        Get
            Select Case Level
                Case DiagnosisLevel.Pass : Return "合格"
                Case DiagnosisLevel.Warning : Return "警告"
                Case Else : Return "失敗"
            End Select
        End Get
    End Property

    Public Overrides Function ToString() As String
        Return "[" & LevelText & "] " & Name & ": " & Message
    End Function
End Class

Public Module SelfDiagnosis

    Private ReadOnly WebhookUrlPattern As New Regex(
        "^https://(discord\.com|discordapp\.com)/api/webhooks/\d+/[\w\-._~]+$",
        RegexOptions.Compiled Or RegexOptions.IgnoreCase)

    ''' <summary>Discord Webhook URL の形式が正しいか (ID とトークンを含む https)。</summary>
    Public Function IsValidWebhookUrl(url As String) As Boolean
        If String.IsNullOrWhiteSpace(url) Then Return False
        Return WebhookUrlPattern.IsMatch(url.Trim())
    End Function

    ''' <summary>スクリーンショット保存先の点検。</summary>
    Public Function DiagnoseScreenshotFolder(folderPath As String) As DiagnosisItem
        Dim item As New DiagnosisItem With {.Name = "スクリーンショット保存先"}
        If String.IsNullOrWhiteSpace(folderPath) Then
            item.Level = DiagnosisLevel.Fail
            item.Message = "保存先フォルダが設定されていません。設定画面で保存先を指定してください。"
            Return item
        End If
        If Not Directory.Exists(folderPath) Then
            item.Level = DiagnosisLevel.Fail
            item.Message = "保存先フォルダが見つかりません: " & folderPath & " (フォルダが移動・削除された可能性があります)"
            Return item
        End If
        Dim count As Integer = 0
        Try
            count = Directory.GetFiles(folderPath, "*.png", SearchOption.TopDirectoryOnly).Length
        Catch ex As Exception
            item.Level = DiagnosisLevel.Warning
            item.Message = "フォルダはありますが中身を数えられませんでした: " & ex.Message
            Return item
        End Try
        item.Level = DiagnosisLevel.Pass
        item.Message = "フォルダが存在します (PNG " & count.ToString() & "件): " & folderPath
        Return item
    End Function

    ''' <summary>VRChatログフォルダ内の最新ログファイル (なければ Nothing)。</summary>
    Public Function FindLatestVrChatLog(logFolder As String) As FileInfo
        If String.IsNullOrWhiteSpace(logFolder) OrElse Not Directory.Exists(logFolder) Then Return Nothing
        Dim files = Directory.GetFiles(logFolder, "output_log_*.txt", SearchOption.AllDirectories)
        If files.Length = 0 Then Return Nothing
        Return files.Select(Function(f) New FileInfo(f)).
                     OrderByDescending(Function(f) f.LastWriteTime).FirstOrDefault()
    End Function

    ''' <summary>VRChatログの検出状態の点検。</summary>
    Public Function DiagnoseVrChatLog(logFolder As String, Optional now As DateTime? = Nothing) As DiagnosisItem
        Dim item As New DiagnosisItem With {.Name = "VRChatログ"}
        If String.IsNullOrWhiteSpace(logFolder) OrElse Not Directory.Exists(logFolder) Then
            item.Level = DiagnosisLevel.Fail
            item.Message = "VRChatのログフォルダが見つかりません: " & logFolder & " (VRChatが未インストールか、プロファイルパスが違う可能性があります)"
            Return item
        End If
        Dim latest = FindLatestVrChatLog(logFolder)
        If latest Is Nothing Then
            item.Level = DiagnosisLevel.Fail
            item.Message = "ログファイル (output_log_*.txt) が見つかりません。VRChatを一度起動すると生成されます。"
            Return item
        End If
        Dim current = If(now, DateTime.Now)
        Dim age = current - latest.LastWriteTime
        item.Message = "最新ログ: " & latest.Name & " (最終更新 " & latest.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") & ")"
        If age.TotalHours >= 24 Then
            item.Level = DiagnosisLevel.Warning
            item.Message &= "。最終更新から24時間以上経っています。VRChatを起動していないとワールド名を検出できません。"
        Else
            item.Level = DiagnosisLevel.Pass
        End If
        Return item
    End Function

    ''' <summary>Webhook URL の形式点検 (到達確認は別メソッド)。</summary>
    Public Function DiagnoseWebhookFormat(serverName As String, url As String) As DiagnosisItem
        Dim displayName = If(String.IsNullOrWhiteSpace(serverName), "(名称未設定)", serverName)
        Dim item As New DiagnosisItem With {.Name = "Webhook形式 (" & displayName & ")"}
        If String.IsNullOrWhiteSpace(url) Then
            item.Level = DiagnosisLevel.Fail
            item.Message = "Webhook URLが入力されていません。"
            Return item
        End If
        If Not IsValidWebhookUrl(url) Then
            item.Level = DiagnosisLevel.Fail
            item.Message = "Webhook URLの形式が正しくありません。Discordの チャンネル設定 > 連携サービス > ウェブフック で発行したURL全体を貼り付けてください。"
            Return item
        End If
        item.Level = DiagnosisLevel.Pass
        item.Message = "URLの形式は正しいです。"
        Return item
    End Function

    ''' <summary>
    ''' Webhook の到達確認。GET で Webhook 情報を取得するだけで、メッセージは投稿しない。
    ''' statusCode: 200=到達OK、404=削除済み/URL誤り、その他=警告。例外時は Nothing。
    ''' </summary>
    Public Function DiagnoseWebhookReachability(serverName As String, statusCode As Integer?) As DiagnosisItem
        Dim displayName = If(String.IsNullOrWhiteSpace(serverName), "(名称未設定)", serverName)
        Dim item As New DiagnosisItem With {.Name = "Webhook接続 (" & displayName & ")"}
        If Not statusCode.HasValue Then
            item.Level = DiagnosisLevel.Fail
            item.Message = "Discordへ接続できませんでした。ネットワーク接続とファイアウォールを確認してください。"
            Return item
        End If
        Select Case statusCode.Value
            Case 200
                item.Level = DiagnosisLevel.Pass
                item.Message = "Discordへ到達できました (投稿はしていません)。"
            Case 401, 404
                item.Level = DiagnosisLevel.Fail
                item.Message = "Webhookが見つかりません (HTTP " & statusCode.Value.ToString() & ")。Webhookが削除されたか、URLが間違っています。"
            Case Else
                item.Level = DiagnosisLevel.Warning
                item.Message = "Discordから応答がありましたが想定外の状態です (HTTP " & statusCode.Value.ToString() & ")。時間をおいて再確認してください。"
        End Select
        Return item
    End Function

    ''' <summary>Webhook へ GET して到達確認の材料となる HTTP ステータスを返す (例外時は Nothing)。</summary>
    Public Async Function GetWebhookStatusAsync(url As String, client As HttpClient) As Task(Of Integer?)
        Try
            Using response = Await client.GetAsync(url)
                Return CInt(response.StatusCode)
            End Using
        Catch
            Return Nothing
        End Try
    End Function

    ''' <summary>診断結果をコピー可能なテキストへ整形する。</summary>
    Public Function FormatReport(items As IEnumerable(Of DiagnosisItem), Optional generatedAt As DateTime? = Nothing) As String
        Dim stamp = If(generatedAt, DateTime.Now)
        Dim lines As New List(Of String) From {
            "VRChat Screenshot Discord 自己診断結果 (" & stamp.ToString("yyyy-MM-dd HH:mm:ss") & ")"}
        For Each item In items
            lines.Add(item.ToString())
        Next
        Dim fails = items.Count(Function(i) i.Level = DiagnosisLevel.Fail)
        Dim warns = items.Count(Function(i) i.Level = DiagnosisLevel.Warning)
        lines.Add("まとめ: 失敗 " & fails.ToString() & "件 / 警告 " & warns.ToString() & "件")
        Return String.Join(Environment.NewLine, lines)
    End Function

End Module
