Imports System.Net
Imports System.Net.Http
Imports System.Net.Sockets
Imports System.Text
Imports Polly.Timeout

''' <summary>
''' DiscordHttpClientFactory の障害注入セルフテスト。
''' モックハンドラで 429/408/500/400/タイムアウト/接続失敗を返し、
''' リトライ回数と二重投稿対策(結果不明では再送しない)を検証する。
''' 本物の Discord へは一切送信しない。
''' 実行: dotnet run --project SelfTest -c Release
''' </summary>
Module SelfTestRunner

    Private passed As Integer = 0
    Private failed As Integer = 0

    Sub Main()
        RunAllAsync().GetAwaiter().GetResult()
        Console.WriteLine($"結果: {passed} passed / {failed} failed")
        Environment.ExitCode = If(failed = 0, 0, 1)
    End Sub

    Private Async Function RunAllAsync() As Task
        Dim feature = FeatureSelfTests.Run()
        passed += feature.Passed
        failed += feature.Failed
        Dim hub = HubSelfTests.Run()
        passed += hub.Passed
        failed += hub.Failed
        Await CaseServerErrorNoRetry()
        Await CaseRequestTimeoutRetry()
        Await CaseRateLimitHonorsRetryAfter()
        Await CaseClientErrorNoRetry()
        Await CaseAttemptTimeoutNoRetry()
        Await CaseConnectionRefusedRetry()
        Await CaseUnknownFailureNoRetry()
        Await CaseRetryExhausted()
    End Function

    Private Sub Check(name As String, condition As Boolean, detail As String)
        If condition Then
            passed += 1
            Console.WriteLine($"PASS: {name} ({detail})")
        Else
            failed += 1
            Console.WriteLine($"FAIL: {name} ({detail})")
        End If
    End Sub

    Private Function MakeClient(mock As MockHandler,
                                Optional maxRetry As Integer = 3,
                                Optional attemptTimeoutMs As Integer = 5000) As HttpClient
        Return DiscordHttpClientFactory.CreateClient(
            mock, maxRetry, TimeSpan.FromMilliseconds(50),
            TimeSpan.FromMilliseconds(attemptTimeoutMs), TimeSpan.FromSeconds(30))
    End Function

    Private Function MakeMultipart() As MultipartFormDataContent
        Dim multipart As New MultipartFormDataContent()
        multipart.Add(New StringContent("{""content"":""test""}", Encoding.UTF8, "application/json"), "payload_json")
        multipart.Add(New ByteArrayContent(New Byte() {1, 2, 3, 4}), "file", "test.png")
        Return multipart
    End Function

    ' 500 は処理適用後にエラーが返った可能性を否定できないため、再送せず
    ' 失敗として表面化すること(二重投稿対策)。Pro版では再送キュー/手動再送へ寄せる
    Private Async Function CaseServerErrorNoRetry() As Task
        Dim mock As New MockHandler()
        mock.EnqueueResponse(HttpStatusCode.InternalServerError)
        mock.EnqueueResponse(HttpStatusCode.BadGateway)
        mock.EnqueueResponse(HttpStatusCode.OK)
        Using client = MakeClient(mock)
            Dim response = Await client.PostAsync("https://example.invalid/webhook", MakeMultipart())
            Check("500は再送しない", response.StatusCode = HttpStatusCode.InternalServerError AndAlso mock.CallCount = 1,
                  $"status={CInt(response.StatusCode)}, calls={mock.CallCount}")
        End Using
    End Function

    ' 408 はリクエスト未処理が明示された応答なので、再送して成功し本文も毎回送れること
    Private Async Function CaseRequestTimeoutRetry() As Task
        Dim mock As New MockHandler()
        mock.EnqueueResponse(HttpStatusCode.RequestTimeout)
        mock.EnqueueResponse(HttpStatusCode.RequestTimeout)
        mock.EnqueueResponse(HttpStatusCode.OK)
        Using client = MakeClient(mock)
            Dim response = Await client.PostAsync("https://example.invalid/webhook", MakeMultipart())
            Check("408x2の後に成功", response.IsSuccessStatusCode AndAlso mock.CallCount = 3,
                  $"status={CInt(response.StatusCode)}, calls={mock.CallCount}")
            Check("リトライ時も本文が送れる", mock.Bodies.All(Function(b) b.Length > 0),
                  $"bodyLengths={String.Join(",", mock.Bodies.Select(Function(b) b.Length))}")
        End Using
    End Function

    ' 429 + Retry-After: 1秒: 待ってから再送して成功すること
    Private Async Function CaseRateLimitHonorsRetryAfter() As Task
        Dim mock As New MockHandler()
        mock.EnqueueResponse(HttpStatusCode.TooManyRequests, retryAfterSeconds:=1)
        mock.EnqueueResponse(HttpStatusCode.OK)
        Using client = MakeClient(mock)
            Dim sw = Diagnostics.Stopwatch.StartNew()
            Dim response = Await client.PostAsync("https://example.invalid/webhook", MakeMultipart())
            sw.Stop()
            Check("429はRetry-Afterを尊重して再送", response.IsSuccessStatusCode AndAlso mock.CallCount = 2 AndAlso sw.ElapsedMilliseconds >= 900,
                  $"status={CInt(response.StatusCode)}, calls={mock.CallCount}, elapsedMs={sw.ElapsedMilliseconds}")
        End Using
    End Function

    ' 400 は再送しても直らないので1回で終わること
    Private Async Function CaseClientErrorNoRetry() As Task
        Dim mock As New MockHandler()
        mock.EnqueueResponse(HttpStatusCode.BadRequest)
        mock.EnqueueResponse(HttpStatusCode.OK)
        Using client = MakeClient(mock)
            Dim response = Await client.PostAsync("https://example.invalid/webhook", MakeMultipart())
            Check("400は再送しない", response.StatusCode = HttpStatusCode.BadRequest AndAlso mock.CallCount = 1,
                  $"status={CInt(response.StatusCode)}, calls={mock.CallCount}")
        End Using
    End Function

    ' 試行タイムアウト: 届いたか不明なので再送せず例外で表面化すること(二重投稿対策)
    Private Async Function CaseAttemptTimeoutNoRetry() As Task
        Dim mock As New MockHandler()
        mock.EnqueueDelay(TimeSpan.FromSeconds(10))
        mock.EnqueueResponse(HttpStatusCode.OK)
        Using client = MakeClient(mock, attemptTimeoutMs:=300)
            Dim caught As Exception = Nothing
            Try
                Await client.PostAsync("https://example.invalid/webhook", MakeMultipart())
            Catch ex As Exception
                caught = ex
            End Try
            Check("タイムアウトは再送しない", TypeOf caught Is TimeoutRejectedException AndAlso mock.CallCount = 1,
                  $"ex={If(caught Is Nothing, "none", caught.GetType().Name)}, calls={mock.CallCount}")
        End Using
    End Function

    ' 接続拒否(未達が確実): 再送して成功すること
    Private Async Function CaseConnectionRefusedRetry() As Task
        Dim mock As New MockHandler()
        mock.EnqueueException(New HttpRequestException("refused",
            New SocketException(CInt(SocketError.ConnectionRefused))))
        mock.EnqueueResponse(HttpStatusCode.OK)
        Using client = MakeClient(mock)
            Dim response = Await client.PostAsync("https://example.invalid/webhook", MakeMultipart())
            Check("接続拒否は再送する", response.IsSuccessStatusCode AndAlso mock.CallCount = 2,
                  $"status={CInt(response.StatusCode)}, calls={mock.CallCount}")
        End Using
    End Function

    ' 結果不明の例外(応答喪失の可能性): 再送せず例外で表面化すること(二重投稿対策)
    Private Async Function CaseUnknownFailureNoRetry() As Task
        Dim mock As New MockHandler()
        mock.EnqueueException(New HttpRequestException("response lost",
            New SocketException(CInt(SocketError.ConnectionReset))))
        mock.EnqueueResponse(HttpStatusCode.OK)
        Using client = MakeClient(mock)
            Dim caught As Exception = Nothing
            Try
                Await client.PostAsync("https://example.invalid/webhook", MakeMultipart())
            Catch ex As Exception
                caught = ex
            End Try
            Check("結果不明の例外は再送しない", TypeOf caught Is HttpRequestException AndAlso mock.CallCount = 1,
                  $"ex={If(caught Is Nothing, "none", caught.GetType().Name)}, calls={mock.CallCount}")
        End Using
    End Function

    ' 429 が続く場合: 上限まで再送して最後の応答を返すこと
    Private Async Function CaseRetryExhausted() As Task
        Dim mock As New MockHandler()
        For i = 1 To 10
            mock.EnqueueResponse(HttpStatusCode.TooManyRequests)
        Next
        Using client = MakeClient(mock, maxRetry:=2)
            Dim response = Await client.PostAsync("https://example.invalid/webhook", MakeMultipart())
            Check("再送上限で打ち切る", response.StatusCode = HttpStatusCode.TooManyRequests AndAlso mock.CallCount = 3,
                  $"status={CInt(response.StatusCode)}, calls={mock.CallCount}")
        End Using
    End Function

    ''' <summary>応答・例外・遅延を順番に返すモックハンドラ。</summary>
    Private Class MockHandler
        Inherits HttpMessageHandler

        Private ReadOnly queue As New Queue(Of Func(Of HttpRequestMessage, Threading.CancellationToken, Task(Of HttpResponseMessage)))()
        Public Property CallCount As Integer = 0
        Public ReadOnly Bodies As New List(Of Byte())()

        Public Sub EnqueueResponse(status As HttpStatusCode, Optional retryAfterSeconds As Integer = 0)
            queue.Enqueue(Function(req, ct)
                              Dim resp As New HttpResponseMessage(status)
                              If retryAfterSeconds > 0 Then
                                  resp.Headers.RetryAfter = New Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(retryAfterSeconds))
                              End If
                              Return Task.FromResult(resp)
                          End Function)
        End Sub

        Public Sub EnqueueException(ex As Exception)
            queue.Enqueue(Function(req, ct) Task.FromException(Of HttpResponseMessage)(ex))
        End Sub

        Public Sub EnqueueDelay(delay As TimeSpan)
            queue.Enqueue(Async Function(req, ct)
                              Await Task.Delay(delay, ct)
                              Return New HttpResponseMessage(HttpStatusCode.OK)
                          End Function)
        End Sub

        Protected Overrides Async Function SendAsync(request As HttpRequestMessage,
                                                     cancellationToken As Threading.CancellationToken) As Task(Of HttpResponseMessage)
            CallCount += 1
            If request.Content IsNot Nothing Then
                Bodies.Add(Await request.Content.ReadAsByteArrayAsync(cancellationToken))
            Else
                Bodies.Add(Array.Empty(Of Byte)())
            End If
            Dim nextStep = queue.Dequeue()
            Return Await nextStep(request, cancellationToken)
        End Function
    End Class

End Module
