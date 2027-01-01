Imports System.Net
Imports System.Net.Http.Headers
Imports Newtonsoft.Json.Linq

''' <summary>
''' hub369: Discord 送信失敗の理由別表示と、429 (レート制限) 時の
''' 1回だけの自動再送の判断ロジック (純ロジック、単体テスト可能)。
'''
''' 方針:
'''   - 失敗は HTTP ステータス別に理由を表示する (DescribeFailure)。
'''   - 自動再送は 429 のときだけ、最大1回 (MaxAutoRetries)。
'''     401/404 等の恒常的エラーは待っても直らないため再送しない。
'''   - 待機時間は Retry-After ヘッダーを最優先し、無ければ応答ボディの
'''     retry_after (秒)、どちらも無ければ短い既定待機 (DefaultRetryDelay)。
'''     異常に長い指定で送信処理が止まり続けないよう上限 (MaxRetryDelay) で丸める。
''' </summary>
Public Module DiscordSendRetryPolicy

    ''' <summary>429 に対する自動再送の上限回数。</summary>
    Public Const MaxAutoRetries As Integer = 1

    ''' <summary>Retry-After も retry_after も無い場合の既定待機。</summary>
    Public ReadOnly DefaultRetryDelay As TimeSpan = TimeSpan.FromSeconds(5)

    ''' <summary>待機時間の上限 (これ以上は待たない)。</summary>
    Public ReadOnly MaxRetryDelay As TimeSpan = TimeSpan.FromMinutes(5)

    ''' <summary>自動再送してよいステータスかどうか。429 のみ。</summary>
    Public Function ShouldAutoRetry(statusCode As HttpStatusCode) As Boolean
        Return statusCode = HttpStatusCode.TooManyRequests
    End Function

    ''' <summary>
    ''' 429 の待機時間を決める。優先順位: Retry-After ヘッダー (秒数指定、
    ''' 次いで日時指定)、応答ボディの retry_after、既定待機。
    ''' </summary>
    Public Function ResolveRetryDelay(retryAfter As RetryConditionHeaderValue,
                                      responseBody As String) As TimeSpan
        Return ResolveRetryDelay(retryAfter, responseBody, DateTimeOffset.UtcNow)
    End Function

    Public Function ResolveRetryDelay(retryAfter As RetryConditionHeaderValue,
                                      responseBody As String,
                                      utcNow As DateTimeOffset) As TimeSpan
        Dim delay As TimeSpan? = Nothing

        If retryAfter IsNot Nothing Then
            If retryAfter.Delta.HasValue Then
                delay = retryAfter.Delta.Value
            ElseIf retryAfter.Date.HasValue Then
                delay = retryAfter.Date.Value - utcNow
            End If
        End If

        If Not delay.HasValue Then
            Dim bodySeconds = TryParseRetryAfterSeconds(responseBody)
            If bodySeconds.HasValue Then
                delay = TimeSpan.FromSeconds(bodySeconds.Value)
            End If
        End If

        If Not delay.HasValue Then
            Return DefaultRetryDelay
        End If

        If delay.Value < TimeSpan.Zero Then
            Return TimeSpan.Zero
        End If

        If delay.Value > MaxRetryDelay Then
            Return MaxRetryDelay
        End If

        Return delay.Value
    End Function

    ''' <summary>応答ボディ (JSON) の retry_after を秒数として読む。読めなければ Nothing。</summary>
    Public Function TryParseRetryAfterSeconds(responseBody As String) As Double?
        If String.IsNullOrWhiteSpace(responseBody) Then
            Return Nothing
        End If

        Try
            Dim token = JObject.Parse(responseBody)("retry_after")
            If token Is Nothing Then
                Return Nothing
            End If

            Dim seconds As Double
            If Double.TryParse(token.ToString(),
                               Globalization.NumberStyles.Float,
                               Globalization.CultureInfo.InvariantCulture, seconds) AndAlso
               seconds >= 0 Then
                Return seconds
            End If
        Catch
            ' JSON でない応答や想定外の形式は既定待機へ落とす
        End Try

        Return Nothing
    End Function

    ''' <summary>Discord のエラーボディ (JSON) の message を取り出す。無ければ空文字。</summary>
    Public Function ExtractDiscordMessage(responseBody As String) As String
        If String.IsNullOrWhiteSpace(responseBody) Then
            Return String.Empty
        End If

        Try
            Dim token = JObject.Parse(responseBody)("message")
            If token IsNot Nothing Then
                Return token.ToString()
            End If
        Catch
            ' JSON でない応答は無視する
        End Try

        Return String.Empty
    End Function

    ''' <summary>HTTP ステータス別の失敗理由 (利用者向け日本語)。</summary>
    Public Function DescribeFailure(statusCode As Integer) As String
        Select Case statusCode
            Case 400
                Return "リクエスト形式が不正です (送信内容を確認してください)"
            Case 401
                Return "認証エラーです (Webhook URL が無効か、Webhook が削除されています)"
            Case 403
                Return "権限がありません (Webhook の権限や送信先チャンネルを確認してください)"
            Case 404
                Return "送信先が見つかりません (Webhook が削除された可能性があります)"
            Case 408
                Return "リクエストがタイムアウトしました"
            Case 429
                Return "レート制限です (Discord から送信間隔の制限を受けました)"
            Case 500
                Return "Discord 側のサーバーエラーです"
            Case 502, 503, 504
                Return "Discord 側または中継サーバーが一時的に応答していません"
            Case Else
                If statusCode >= 500 Then
                    Return "Discord 側のサーバーエラーです"
                End If

                If statusCode >= 400 Then
                    Return "リクエストが拒否されました (設定を確認してください)"
                End If

                Return "不明な応答です"
        End Select
    End Function

    ''' <summary>ログ表示用の失敗文字列: "HTTP 429: 理由 (Discord: メッセージ)" 形式。</summary>
    Public Function FormatFailure(statusCode As Integer, Optional responseBody As String = "") As String
        Dim text As String = "HTTP " & statusCode & ": " & DescribeFailure(statusCode)
        Dim discordMessage As String = ExtractDiscordMessage(responseBody)

        If Not String.IsNullOrWhiteSpace(discordMessage) Then
            text &= " (Discord: " & discordMessage & ")"
        End If

        Return text
    End Function

End Module
