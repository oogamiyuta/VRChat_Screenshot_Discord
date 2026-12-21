Imports System.Net
Imports System.Net.Http
Imports System.Net.Sockets
Imports Polly.Timeout

''' <summary>
''' Discord 送信の成否分類 (decision15: 永続リトライキュー用)。
'''
''' Http.Resilience の自動リトライ方針 (429/408/接続確立前失敗のみ、5xx は
''' 再送しない) と矛盾しないよう、キュー側の自動再送も
''' 「メッセージが作成されていないことが確実」な失敗だけに限定する。
'''   - Retryable: 429/408 (Resilience の上限到達後) / 名前解決失敗 /
'''     接続拒否等の接続確立前失敗。自動再送してよい。
'''   - NeedsConfirmation: 5xx / タイムアウト / 結果不明の例外。
'''     投稿済みの可能性があるため自動再送せず、手動再送に委ねる
'''     (Discord 側を確認してから送れるので二重投稿を避けられる)。
'''   - Permanent: 400/401/403/404 等。再送しても直らない。手動再送のみ可能
'''     (設定を直した後に送り直せるよう、キューには残す)。
''' </summary>
Public Enum SendFailureKind
    None = 0
    Retryable = 1
    NeedsConfirmation = 2
    Permanent = 3
End Enum

Public Class SendResult
    Public Property Success As Boolean
    Public Property Kind As SendFailureKind = SendFailureKind.None
    Public Property StatusCode As Integer = 0
    Public Property Message As String = String.Empty
    Public Property ResponseBody As String = String.Empty

    Public Shared Function Ok(statusCode As Integer, Optional responseBody As String = "") As SendResult
        Return New SendResult With {
            .Success = True, .Kind = SendFailureKind.None,
            .StatusCode = statusCode, .ResponseBody = If(responseBody, String.Empty)}
    End Function

    Public Shared Function FromHttpStatus(statusCode As HttpStatusCode, Optional responseBody As String = "") As SendResult
        Return New SendResult With {
            .Success = False,
            .Kind = ClassifyHttpStatus(statusCode),
            .StatusCode = CInt(statusCode),
            .Message = "HTTP " & CInt(statusCode),
            .ResponseBody = If(responseBody, String.Empty)}
    End Function

    Public Shared Function FromException(ex As Exception) As SendResult
        Return New SendResult With {
            .Success = False,
            .Kind = ClassifyException(ex),
            .Message = ex.GetType().Name & ": " & ex.Message}
    End Function

    Public Shared Function ClassifyHttpStatus(statusCode As HttpStatusCode) As SendFailureKind
        Dim code As Integer = CInt(statusCode)
        If code >= 200 AndAlso code < 300 Then Return SendFailureKind.None
        If statusCode = HttpStatusCode.TooManyRequests OrElse
           statusCode = HttpStatusCode.RequestTimeout Then
            Return SendFailureKind.Retryable
        End If
        If code >= 500 Then Return SendFailureKind.NeedsConfirmation
        Return SendFailureKind.Permanent
    End Function

    Public Shared Function ClassifyException(ex As Exception) As SendFailureKind
        ' タイムアウトは「届いたかどうか不明」なので自動再送しない
        If TypeOf ex Is TimeoutRejectedException Then
            Return SendFailureKind.NeedsConfirmation
        End If
        If TypeOf ex Is TaskCanceledException OrElse TypeOf ex Is OperationCanceledException Then
            Return SendFailureKind.NeedsConfirmation
        End If

        Dim httpEx = TryCast(ex, HttpRequestException)
        If httpEx IsNot Nothing Then
            If httpEx.HttpRequestError = HttpRequestError.NameResolutionError Then
                Return SendFailureKind.Retryable
            End If
            Dim socketEx = TryCast(httpEx.InnerException, SocketException)
            If socketEx IsNot Nothing Then
                Select Case socketEx.SocketErrorCode
                    Case SocketError.ConnectionRefused,
                         SocketError.HostNotFound,
                         SocketError.NetworkUnreachable,
                         SocketError.HostUnreachable,
                         SocketError.NetworkDown,
                         SocketError.HostDown
                        Return SendFailureKind.Retryable
                End Select
            End If
        End If

        ' その他は結果不明として扱い、自動再送しない (二重投稿対策)
        Return SendFailureKind.NeedsConfirmation
    End Function
End Class

''' <summary>送信先1件分 (グリッドの ON 行)。</summary>
Public Class SendDestination
    Public Property ServerName As String = String.Empty
    Public Property WebhookUrl As String = String.Empty
End Class

''' <summary>Embed フィールド1件分。</summary>
Public Class EmbedFieldInfo
    Public Property Name As String = String.Empty
    Public Property Value As String = String.Empty
    Public Property Inline As Boolean = True
End Class

''' <summary>
''' 1回の送信の文脈。共通コードが組み立て、Pro 版フック
''' (Form1.ProSendHook / ProAfterSend) がフォーラム投稿先や
''' 追加 Embed フィールド等を差し込むための受け渡し用。
''' </summary>
Public Class SendContext
    Public Property WebhookUrl As String = String.Empty
    Public Property ServerName As String = String.Empty
    Public Property WorldName As String = String.Empty
    ''' <summary>hub467: 振り分けに使った VRChat インスタンス種別名 (表示・Pro連携用)。</summary>
    Public Property InstanceTypeName As String = String.Empty
    Public Property ImagePaths As New List(Of String)
    Public Property CaptureTime As DateTime = DateTime.Now
    Public Property ExtraEmbedFields As New List(Of EmbedFieldInfo)
    ''' <summary>フォーラムチャンネルへ新規スレッドで投稿する場合のスレッド名。</summary>
    Public Property ThreadName As String = String.Empty
    ''' <summary>フォーラムの既存スレッドへ投稿する場合のスレッドID。</summary>
    Public Property ThreadId As String = String.Empty
End Class
