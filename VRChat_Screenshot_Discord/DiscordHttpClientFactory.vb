Imports System.Net
Imports System.Net.Http
Imports System.Net.Sockets
Imports Microsoft.Extensions.Http.Resilience
Imports Polly
Imports Polly.Retry
Imports Polly.Timeout

''' <summary>
''' Discord Webhook 送信(と GitHub のバージョン確認 GET)用の HttpClient 工場。
''' Microsoft.Extensions.Http.Resilience(MIT)の ResilienceHandler で
''' リトライとタイムアウトを標準化する。DI コンテナを使わない WinForms 向けに、
''' 公式推奨の静的クライアント方式(ResilienceHandler + SocketsHttpHandler)で組む。
'''
''' 二重投稿対策(非冪等 POST の設計判断):
''' Webhook POST は、送信が成功したのに応答だけ失われると、再送で二重投稿になる。
''' そのため自動リトライは「メッセージが作成されていない」ことが確実な場合だけに限定する。
'''   - 応答あり: 429(Retry-After を尊重)/ 408 のみリトライ
'''   - 5xx は、Discord 側や中継ゲートウェイが処理適用後にエラーを返した可能性を
'''     否定できないためリトライしない。失敗として表面化させ、Pro 版では
'''     再送キューへ入れて、Discord 側を確認してから手動再送する
'''   - 例外: 接続確立前に失敗したことが確実なもの
'''     (名前解決失敗、接続拒否、ネットワーク到達不可等)のみリトライ
'''   - タイムアウトと、その他の例外(応答喪失の可能性あり)はリトライしない。
'''     失敗として表面化させ、Pro 版では再送キューへ入れて手動再送に委ねる
'''     (手動なら Discord 側を確認してから再送できる)。
''' サーキットブレーカーとレートリミッターは入れない。スクリーンショット送信は
''' 低頻度で、ブレーカーが開くと正常な送信まで落としてしまうため。
''' </summary>
Public Module DiscordHttpClientFactory

    ' 本番設定。画像アップロード(最大10MB)を考慮して試行タイムアウトは長めに取る。
    Public Const DefaultMaxRetryAttempts As Integer = 3
    Public ReadOnly DefaultBaseDelay As TimeSpan = TimeSpan.FromSeconds(2)
    Public ReadOnly DefaultAttemptTimeout As TimeSpan = TimeSpan.FromSeconds(60)
    Public ReadOnly DefaultTotalTimeout As TimeSpan = TimeSpan.FromSeconds(180)

    ''' <summary>本番用クライアント。アプリ全体で1つを共有する想定。</summary>
    Public Function CreateClient() As HttpClient
        Dim socketHandler As New SocketsHttpHandler With {
            .PooledConnectionLifetime = TimeSpan.FromMinutes(15)
        }
        Return CreateClient(socketHandler, DefaultMaxRetryAttempts, DefaultBaseDelay,
                            DefaultAttemptTimeout, DefaultTotalTimeout)
    End Function

    ''' <summary>
    ''' 内側ハンドラと各値を差し替えられる版。障害注入セルフテスト用。
    ''' </summary>
    Public Function CreateClient(innerHandler As HttpMessageHandler,
                                 maxRetryAttempts As Integer,
                                 baseDelay As TimeSpan,
                                 attemptTimeout As TimeSpan,
                                 totalTimeout As TimeSpan) As HttpClient
        Dim retryOptions As New HttpRetryStrategyOptions With {
            .MaxRetryAttempts = maxRetryAttempts,
            .Delay = baseDelay,
            .BackoffType = DelayBackoffType.Exponential,
            .UseJitter = True,
            .ShouldHandle = AddressOf ShouldRetry
        }

        Dim pipeline = New ResiliencePipelineBuilder(Of HttpResponseMessage)() _
            .AddTimeout(totalTimeout) _
            .AddRetry(retryOptions) _
            .AddTimeout(attemptTimeout) _
            .Build()

        Dim resilienceHandler As New ResilienceHandler(pipeline) With {
            .InnerHandler = innerHandler
        }

        ' タイムアウトはパイプライン側(試行/全体)で管理するので、
        ' HttpClient 自体のタイムアウトは無効化する。
        Return New HttpClient(resilienceHandler) With {
            .Timeout = Threading.Timeout.InfiniteTimeSpan
        }
    End Function

    ''' <summary>
    ''' 自動リトライしてよい失敗かどうか。二重投稿を避けるため保守的に判定する。
    ''' </summary>
    Private Function ShouldRetry(args As RetryPredicateArguments(Of HttpResponseMessage)) As ValueTask(Of Boolean)
        Dim outcome = args.Outcome

        If outcome.Result IsNot Nothing Then
            Dim status = outcome.Result.StatusCode
            ' 429 は Retry-After ヘッダーを尊重して待つ(HttpRetryStrategyOptions の既定動作)。
            ' 408 はリクエスト未処理が明示された応答なので再送してよい。
            ' 5xx は処理適用後にエラーが返った可能性を否定できないため再送しない。
            ' 400/401/404 等のクライアントエラーは再送しても直らないので対象外。
            Return New ValueTask(Of Boolean)(
                status = HttpStatusCode.TooManyRequests OrElse
                status = HttpStatusCode.RequestTimeout)
        End If

        Dim ex = outcome.Exception
        If ex Is Nothing Then
            Return New ValueTask(Of Boolean)(False)
        End If

        ' タイムアウトは「届いたかどうか不明」なので再送しない。
        If TypeOf ex Is TimeoutRejectedException Then
            Return New ValueTask(Of Boolean)(False)
        End If

        Dim httpEx = TryCast(ex, HttpRequestException)
        If httpEx IsNot Nothing Then
            ' 名前解決失敗はリクエストが一切送られていないので安全。
            If httpEx.HttpRequestError = HttpRequestError.NameResolutionError Then
                Return New ValueTask(Of Boolean)(True)
            End If

            ' 接続確立前の失敗が確実なソケットエラーだけ再送する。
            ' ConnectionReset / TimedOut 等は応答喪失の可能性があるので対象外。
            Dim socketEx = TryCast(httpEx.InnerException, SocketException)
            If socketEx IsNot Nothing Then
                Select Case socketEx.SocketErrorCode
                    Case SocketError.ConnectionRefused,
                         SocketError.HostNotFound,
                         SocketError.NetworkUnreachable,
                         SocketError.HostUnreachable,
                         SocketError.NetworkDown,
                         SocketError.HostDown
                        Return New ValueTask(Of Boolean)(True)
                End Select
            End If
        End If

        Return New ValueTask(Of Boolean)(False)
    End Function

End Module
