Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Net.Sockets
Imports Polly.Timeout

''' <summary>
''' decision15/25/26/30 のセルフテスト (モック/一時ファイルのみ、実Discordへ送信しない)。
''' DPAPI暗号化・永続リトライキュー・画像変換・遅延送信・プロファイル・PNG完了検知。
''' </summary>
Module FeatureSelfTests

    Private passed As Integer = 0
    Private failed As Integer = 0

    Public Function Run() As (Passed As Integer, Failed As Integer)
        Dim tempRoot As String = Path.Combine(Path.GetTempPath(),
            "vsd-selftest-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(tempRoot)
        Try
            TestSecretProtector()
            TestClassification()
            TestDiscordSendRetryPolicy()
            TestRetryQueue(tempRoot)
            TestDelayedScheduler()
            TestProfileStore(tempRoot)
            TestPngCompleteness(tempRoot)
            TestImagePreparer(tempRoot)
            TestReviewHardening(tempRoot)
            TestImagePreparerOversized(tempRoot)
            TestSendTimeOnlyConversion(tempRoot)
            TestWebhookRouter(tempRoot)
            TestDelayedRoutingContext()
            TestRoutingPendingQueue(tempRoot)
            TestSendPreviewQueue()
            TestSentLedger(tempRoot)
        Finally
            Try
                Directory.Delete(tempRoot, True)
            Catch
            End Try
        End Try
        Return (passed, failed)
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

    Private Const SampleWebhook As String =
        "https://discord.com/api/webhooks/123456789012345678/abcdefSECRETtokenXYZ"

    Private Sub TestSecretProtector()
        Dim protectedValue As String = WebhookSecretProtector.Protect(SampleWebhook)
        Check("DPAPI暗号化で平文が残らない",
              protectedValue.StartsWith(WebhookSecretProtector.ProtectedPrefix) AndAlso
              Not protectedValue.Contains("SECRET"),
              "prefix=" & protectedValue.Substring(0, Math.Min(9, protectedValue.Length)))
        Check("DPAPI復号で元に戻る",
              WebhookSecretProtector.Unprotect(protectedValue) = SampleWebhook, "roundtrip")
        Check("DPAPI暗号化は冪等",
              WebhookSecretProtector.Protect(protectedValue) = protectedValue, "idempotent")
        Check("旧形式の平文はそのまま読める(移行)",
              WebhookSecretProtector.Unprotect(SampleWebhook) = SampleWebhook, "plaintext passthrough")
        Check("壊れた暗号文は空文字になる",
              WebhookSecretProtector.Unprotect(WebhookSecretProtector.ProtectedPrefix & "!!!") = String.Empty,
              "broken -> empty")
        Dim masked As String = WebhookSecretProtector.MaskForDisplay(SampleWebhook)
        Check("マスク表示は末尾4文字のみ",
              masked = "********nXYZ" AndAlso Not masked.Contains("SECRET"), masked)
        ' hub351: 暗号化済みの値もマスク表示は末尾4文字のみで、平文は出ない
        Check("hub351 暗号文のマスク表示も末尾4文字のみ",
              WebhookSecretProtector.MaskForDisplay(protectedValue) = "********nXYZ",
              WebhookSecretProtector.MaskForDisplay(protectedValue))
        Check("hub351 空文字は暗号化せず空のまま",
              WebhookSecretProtector.Protect(String.Empty) = String.Empty AndAlso
              WebhookSecretProtector.Unprotect(String.Empty) = String.Empty, "empty roundtrip")
        Check("hub351 平文は次回保存で暗号化へ移行できる",
              WebhookSecretProtector.IsProtected(WebhookSecretProtector.Protect(SampleWebhook)) AndAlso
              Not WebhookSecretProtector.IsProtected(SampleWebhook), "migration protect")
        Check("同一性ハッシュは安定しURLを含まない",
              WebhookSecretProtector.IdentityHash(SampleWebhook) =
              WebhookSecretProtector.IdentityHash(SampleWebhook) AndAlso
              Not WebhookSecretProtector.IdentityHash(SampleWebhook).Contains("discord"),
              "hash")
    End Sub

    Private Sub TestClassification()
        Check("429は自動再送可",
              SendResult.ClassifyHttpStatus(HttpStatusCode.TooManyRequests) = SendFailureKind.Retryable, "429")
        Check("408は自動再送可",
              SendResult.ClassifyHttpStatus(HttpStatusCode.RequestTimeout) = SendFailureKind.Retryable, "408")
        Check("500は要確認(自動再送しない)",
              SendResult.ClassifyHttpStatus(HttpStatusCode.InternalServerError) = SendFailureKind.NeedsConfirmation, "500")
        Check("404は恒久的失敗",
              SendResult.ClassifyHttpStatus(HttpStatusCode.NotFound) = SendFailureKind.Permanent, "404")
        Check("タイムアウトは要確認",
              SendResult.ClassifyException(New TimeoutRejectedException()) = SendFailureKind.NeedsConfirmation, "timeout")
        Check("接続拒否は自動再送可",
              SendResult.ClassifyException(New HttpRequestException("refused",
                  New SocketException(CInt(SocketError.ConnectionRefused)))) = SendFailureKind.Retryable,
              "conn refused")
        Check("結果不明の例外は要確認",
              SendResult.ClassifyException(New HttpRequestException("lost",
                  New SocketException(CInt(SocketError.ConnectionReset)))) = SendFailureKind.NeedsConfirmation,
              "conn reset")
    End Sub

    ' hub369: 失敗理由のステータス別表示と、429 のときだけの1回再送ポリシー
    Private Sub TestDiscordSendRetryPolicy()
        Check("hub369 自動再送は429のみ",
              DiscordSendRetryPolicy.ShouldAutoRetry(HttpStatusCode.TooManyRequests) AndAlso
              Not DiscordSendRetryPolicy.ShouldAutoRetry(HttpStatusCode.Unauthorized) AndAlso
              Not DiscordSendRetryPolicy.ShouldAutoRetry(HttpStatusCode.NotFound) AndAlso
              Not DiscordSendRetryPolicy.ShouldAutoRetry(HttpStatusCode.InternalServerError),
              "429 only")
        Check("hub369 自動再送は最大1回",
              DiscordSendRetryPolicy.MaxAutoRetries = 1, "max=" & DiscordSendRetryPolicy.MaxAutoRetries)
        Check("hub369 401の理由は認証エラー",
              DiscordSendRetryPolicy.DescribeFailure(401).Contains("認証"), DiscordSendRetryPolicy.DescribeFailure(401))
        Check("hub369 404の理由は送信先なし",
              DiscordSendRetryPolicy.DescribeFailure(404).Contains("見つかりません"), DiscordSendRetryPolicy.DescribeFailure(404))
        Check("hub369 429の理由はレート制限",
              DiscordSendRetryPolicy.DescribeFailure(429).Contains("レート制限"), DiscordSendRetryPolicy.DescribeFailure(429))
        Check("hub369 500の理由はサーバーエラー",
              DiscordSendRetryPolicy.DescribeFailure(500).Contains("サーバーエラー"), DiscordSendRetryPolicy.DescribeFailure(500))
        Check("hub369 表示にはステータスとDiscordメッセージを含む",
              DiscordSendRetryPolicy.FormatFailure(429, "{""message"":""You are being rate limited."",""retry_after"":2}") =
              "HTTP 429: " & DiscordSendRetryPolicy.DescribeFailure(429) & " (Discord: You are being rate limited.)",
              DiscordSendRetryPolicy.FormatFailure(429, "{""message"":""You are being rate limited."",""retry_after"":2}"))
        Dim headerDelay = DiscordSendRetryPolicy.ResolveRetryDelay(
            New System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7)), "{""retry_after"":2}")
        Check("hub369 Retry-Afterヘッダーが最優先",
              headerDelay = TimeSpan.FromSeconds(7), "delay=" & headerDelay.TotalSeconds)
        Dim bodyDelay = DiscordSendRetryPolicy.ResolveRetryDelay(
            Nothing, "{""message"":""rate limited"",""retry_after"":2.5}")
        Check("hub369 ヘッダー無しではボディのretry_afterを使う",
              bodyDelay = TimeSpan.FromSeconds(2.5), "delay=" & bodyDelay.TotalSeconds)
        Dim defaultDelay = DiscordSendRetryPolicy.ResolveRetryDelay(Nothing, "")
        Check("hub369 どちらも無ければ既定待機",
              defaultDelay = DiscordSendRetryPolicy.DefaultRetryDelay, "delay=" & defaultDelay.TotalSeconds)
        Dim now As New DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)
        Dim dateDelay = DiscordSendRetryPolicy.ResolveRetryDelay(
            New System.Net.Http.Headers.RetryConditionHeaderValue(now.AddSeconds(30)), "", now)
        Check("hub369 Retry-After日時指定も守る",
              dateDelay = TimeSpan.FromSeconds(30), "delay=" & dateDelay.TotalSeconds)
        Dim cappedDelay = DiscordSendRetryPolicy.ResolveRetryDelay(
            New System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(2)), "")
        Check("hub369 異常に長い待機は上限で丸める",
              cappedDelay = DiscordSendRetryPolicy.MaxRetryDelay, "delay=" & cappedDelay.TotalSeconds)
        Check("hub369 壊れたボディは既定待機へ落とす",
              DiscordSendRetryPolicy.ResolveRetryDelay(Nothing, "not json") = DiscordSendRetryPolicy.DefaultRetryDelay,
              "fallback")
    End Sub

    Private Sub TestRetryQueue(tempRoot As String)
        Dim imagePath As String = Path.Combine(tempRoot, "shot.png")
        File.WriteAllBytes(imagePath, New Byte() {1, 2, 3, 4})
        Dim queuePath As String = Path.Combine(tempRoot, "RetryQueue.json")
        Dim queue As New PersistentRetryQueue(queuePath)
        Dim now As DateTime = DateTime.UtcNow

        Dim retryable = SendResult.FromHttpStatus(HttpStatusCode.TooManyRequests)
        Dim item = queue.Enqueue(imagePath, "WorldA", "server1", SampleWebhook, retryable, now)
        Check("キューへ入る", queue.Count = 1, "count=" & queue.Count)

        Dim dup = queue.Enqueue(imagePath, "WorldA", "server1", SampleWebhook, retryable, now)
        Check("同じ写真×送信先は二重に入らない",
              queue.Count = 1 AndAlso dup.Id = item.Id, "dedup")

        Dim fileText As String = File.ReadAllText(queuePath)
        Check("キューファイルに平文Webhookが残らない",
              Not fileText.Contains("SECRET") AndAlso fileText.Contains("dpapi:v1:"), "protected in file")

        Check("期限前は自動再送対象でない",
              queue.DueItems(now).Count = 0, "not due yet")
        Check("期限到来で自動再送対象になる",
              queue.DueItems(now.AddMinutes(2)).Count = 1, "due")

        ' 5xx は要確認として入り、自動再送対象にならない
        Dim image2 As String = Path.Combine(tempRoot, "shot2.png")
        File.WriteAllBytes(image2, New Byte() {5, 6, 7})
        Dim needsItem = queue.Enqueue(image2, "WorldA", "server1", SampleWebhook,
            SendResult.FromHttpStatus(HttpStatusCode.InternalServerError), now)
        Check("5xxは要確認で自動再送されない",
              needsItem.Kind = SendFailureKind.NeedsConfirmation AndAlso
              queue.DueItems(now.AddHours(2)).All(Function(i) i.Id <> needsItem.Id),
              "needs confirmation")

        ' 永続化: 再読み込みで残る
        Dim reloaded As New PersistentRetryQueue(queuePath)
        reloaded.Load()
        Check("再起動後もキューが残る", reloaded.Count = 2, "count=" & reloaded.Count)
        Check("復号してWebhookを取り出せる",
              reloaded.Snapshot()(0).WebhookUrl = SampleWebhook, "unprotect")

        ' バックオフと上限
        Dim target = reloaded.Snapshot().First(Function(i) i.Id = item.Id)
        For i As Integer = 1 To PersistentRetryQueue.MaxAutoAttempts
            reloaded.MarkFailure(target, retryable, now)
        Next
        Check("上限到達で自動再送を止める",
              target.Kind = SendFailureKind.NeedsConfirmation AndAlso Not target.IsAutoRetryable,
              "attempts=" & target.Attempts)

        reloaded.MarkSuccess(target)
        Check("成功でキューから消える", reloaded.Count = 1, "count=" & reloaded.Count)
    End Sub

    Private Sub TestDelayedScheduler()
        Dim scheduler As New DelayedSendScheduler()
        Dim now As DateTime = DateTime.UtcNow
        Dim pending = scheduler.Schedule("C:\pics\a.png", 10, now)
        Check("遅延予約できる", scheduler.Count = 1 AndAlso pending.RemainingSeconds(now) = 10,
              "remaining=" & pending.RemainingSeconds(now))
        Dim dup = scheduler.Schedule("C:\pics\a.png", 10, now)
        Check("同じ画像は二重予約しない", scheduler.Count = 1 AndAlso dup.Id = pending.Id, "dedup")
        Check("期限前は取り出せない", scheduler.TakeDue(now.AddSeconds(5)).Count = 0, "not due")
        Check("キャンセルできる", scheduler.Cancel(pending.Id) AndAlso scheduler.Count = 0, "cancel")

        scheduler.Schedule("C:\pics\b.png", 5, now)
        scheduler.Schedule("C:\pics\c.png", 30, now)
        Dim due = scheduler.TakeDue(now.AddSeconds(10))
        Check("期限到来分だけ取り出す", due.Count = 1 AndAlso scheduler.Count = 1,
              "due=" & due.Count)
        Check("全キャンセルできる", scheduler.CancelAll() = 1 AndAlso scheduler.Count = 0, "cancel all")
    End Sub

    Private Sub TestProfileStore(tempRoot As String)
        Dim storePath As String = Path.Combine(tempRoot, "SendProfiles.json")
        Dim store As New SendProfileStore(storePath)
        Dim profile As New SendProfile With {.Name = "自宅"}
        Dim row As New SendProfileRow With {.OnOff = True, .ServerName = "server1"}
        row.WebhookUrl = SampleWebhook
        profile.Rows.Add(row)
        store.Upsert(profile)

        Dim fileText As String = File.ReadAllText(storePath)
        Check("プロファイルに平文Webhookが残らない",
              Not fileText.Contains("SECRET") AndAlso fileText.Contains("dpapi:v1:"), "protected")

        Dim reloaded As New SendProfileStore(storePath)
        reloaded.Load()
        Check("プロファイルを読み戻せる",
              reloaded.Find("自宅") IsNot Nothing AndAlso
              reloaded.Find("自宅").Rows(0).WebhookUrl = SampleWebhook, "reload")

        ' 平文が混ざった旧形式ファイルの移行
        Dim legacyPath As String = Path.Combine(tempRoot, "LegacyProfiles.json")
        File.WriteAllText(legacyPath,
            "[{""Name"":""旧"",""Rows"":[{""OnOff"":true,""ServerName"":""s"",""WebhookUrlProtected"":""" &
            SampleWebhook & """}]}]")
        Dim legacy As New SendProfileStore(legacyPath)
        legacy.Load()
        Check("平文混入を検知する", legacy.MigrationNeeded, "migration needed")
        legacy.Save()
        Check("保存で暗号化へ移行する",
              Not File.ReadAllText(legacyPath).Contains("SECRET"), "migrated")
    End Sub

    Private Sub TestPngCompleteness(tempRoot As String)
        Dim pngPath As String = Path.Combine(tempRoot, "complete.png")
        Using bitmap As New Bitmap(64, 64)
            bitmap.Save(pngPath, ImageFormat.Png)
        End Using
        Check("完成PNGは完了判定になる", FileReadyWaiter.IsPngComplete(pngPath), "complete")

        Dim bytes As Byte() = File.ReadAllBytes(pngPath)
        Dim truncatedPath As String = Path.Combine(tempRoot, "truncated.png")
        File.WriteAllBytes(truncatedPath, bytes.Take(bytes.Length - 20).ToArray())
        Check("途中で切れたPNGは未完了判定になる",
              Not FileReadyWaiter.IsPngComplete(truncatedPath), "truncated")

        Dim textPath As String = Path.Combine(tempRoot, "notpng.bin")
        File.WriteAllBytes(textPath, New Byte() {1, 2, 3, 4, 5, 6, 7, 8, 9, 10,
                                                 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21})
        Check("PNG以外は従来判定(True)", FileReadyWaiter.IsPngComplete(textPath), "non-png")
    End Sub

    Private Sub TestImagePreparer(tempRoot As String)
        ' ノイズ画像 (圧縮が効きにくい) を作る
        Dim pngPath As String = Path.Combine(tempRoot, "noise.png")
        Dim random As New Random(42)
        Using bitmap As New Bitmap(1600, 1200)
            For y As Integer = 0 To bitmap.Height - 1 Step 2
                For x As Integer = 0 To bitmap.Width - 1 Step 2
                    Dim c As Color = Color.FromArgb(random.Next(256), random.Next(256), random.Next(256))
                    bitmap.SetPixel(x, y, c)
                    If x + 1 < bitmap.Width Then bitmap.SetPixel(x + 1, y, c)
                    If y + 1 < bitmap.Height Then bitmap.SetPixel(x, y + 1, c)
                    If x + 1 < bitmap.Width AndAlso y + 1 < bitmap.Height Then bitmap.SetPixel(x + 1, y + 1, c)
                Next
            Next
            bitmap.Save(pngPath, ImageFormat.Png)
        End Using
        Dim originalSize As Long = New FileInfo(pngPath).Length
        Check("テスト用PNGが上限より大きい", originalSize > 200 * 1024, "size=" & originalSize)

        Dim prepared = DiscordImagePreparer.Prepare(pngPath, 200 * 1024, True)
        Check("上限以下へJPEG変換される",
              prepared.WasConverted AndAlso prepared.Bytes.LongLength <= 200 * 1024,
              "bytes=" & prepared.Bytes.LongLength)
        Check("変換時は拡張子が.jpgになる",
              prepared.FileName.EndsWith(".jpg") AndAlso prepared.ContentType = "image/jpeg",
              prepared.FileName)
        Check("JPEGマジックナンバーである",
              prepared.Bytes(0) = &HFF AndAlso prepared.Bytes(1) = &HD8, "jpeg magic")

        ' 極小上限ではリサイズまで行われる
        Dim tiny = DiscordImagePreparer.Prepare(pngPath, 20 * 1024, True)
        Check("極小上限ではリサイズして収める",
              tiny.Bytes.LongLength <= 20 * 1024 AndAlso tiny.Width < 1600,
              $"bytes={tiny.Bytes.LongLength}, width={tiny.Width}")

        ' hub291: 変換情報 (変換前後サイズ・品質・倍率) が残り、原画ファイルは不変
        Check("変換前後サイズと品質が記録される",
              prepared.OriginalSizeBytes = originalSize AndAlso
              prepared.FinalSizeBytes = prepared.Bytes.LongLength AndAlso
              prepared.Quality >= 1 AndAlso prepared.Quality <= 100 AndAlso
              prepared.Scale <= 1.0,
              $"orig={prepared.OriginalSizeBytes}, final={prepared.FinalSizeBytes}, q={prepared.Quality}")
        Dim described As String = DiscordImagePreparer.DescribeConversion(prepared)
        Check("変換サマリに品質と前後サイズが入る",
              described.Contains("quality=") AndAlso
              described.Contains(originalSize.ToString()) AndAlso
              described.Contains(prepared.Bytes.LongLength.ToString()),
              described)
        Check("長辺上限の倍率 (8Kは0.5、FHDは1.0)",
              Math.Abs(DiscordImagePreparer.LongEdgeScale(7680, 4320) - 0.5) < 0.001 AndAlso
              DiscordImagePreparer.LongEdgeScale(1920, 1080) = 1.0,
              "long edge scale")

        Dim off = DiscordImagePreparer.Prepare(pngPath, 200 * 1024, False)
        Check("圧縮OFFでは原画のまま",
              Not off.WasConverted AndAlso off.Bytes.LongLength = originalSize, "compression off")

        Dim under = DiscordImagePreparer.Prepare(pngPath, originalSize + 1024, True)
        Check("上限以下では原画のまま",
              Not under.WasConverted AndAlso under.FileName.EndsWith(".png"), "under limit")
    End Sub

    ' 代替レビュー指摘 (再送競合/残留項目/送信中永続化/旧形式移行/
    ' DPAPI復号失敗/破損設定) の回帰テスト。モック・一時ファイルのみ。
    Private Sub TestReviewHardening(tempRoot As String)
        Dim now As DateTime = DateTime.UtcNow
        Dim retryable = SendResult.FromHttpStatus(HttpStatusCode.TooManyRequests)
        Dim needsConfirm = SendResult.FromHttpStatus(HttpStatusCode.InternalServerError)

        ' --- 送信中クレーム: 二重クレーム不可、期限到来でも対象外 ---
        Dim img1 As String = Path.Combine(tempRoot, "claim.png")
        File.WriteAllBytes(img1, New Byte() {1, 1, 1})
        Dim qPath As String = Path.Combine(tempRoot, "ClaimQueue.json")
        Dim q As New PersistentRetryQueue(qPath)
        Dim item = q.Enqueue(img1, "WorldA", "server1", SampleWebhook, retryable, now)
        Check("クレームできる", q.TryClaim(item, now), "claim")
        Check("二重クレームはできない (手動/自動競合防止)",
              Not q.TryClaim(item, now), "double claim blocked")
        Check("クレーム中は自動再送対象でない",
              q.DueItems(now.AddHours(2)).Count = 0, "claimed not due")
        Check("クレームが永続化される",
              File.ReadAllText(qPath).Contains("InFlightSinceUtc"), "persisted")

        ' --- 送信中終了: 再読み込みで要確認へ落ち、自動再送されない ---
        Dim q2 As New PersistentRetryQueue(qPath)
        q2.Load()
        Dim interrupted = q2.Snapshot()(0)
        Check("送信中終了は要確認になる",
              interrupted.Kind = SendFailureKind.NeedsConfirmation AndAlso
              Not interrupted.InFlightSinceUtc.HasValue AndAlso
              q2.DueItems(now.AddHours(2)).Count = 0, "interrupted -> needs confirmation")

        ' --- 既存項目の分類エスカレーション (自動再送可 -> 要確認) ---
        Dim img2 As String = Path.Combine(tempRoot, "escalate.png")
        File.WriteAllBytes(img2, New Byte() {2, 2, 2})
        Dim esc = q2.Enqueue(img2, "WorldA", "server1", SampleWebhook, retryable, now)
        Dim esc2 = q2.Enqueue(img2, "WorldA", "server1", SampleWebhook, needsConfirm, now)
        Check("結果不明で失敗したら自動再送を止める",
              esc.Id = esc2.Id AndAlso esc2.Kind = SendFailureKind.NeedsConfirmation,
              "escalated")

        ' --- キュー外成功で残留項目が消える ---
        Dim removed As Integer = q2.RemoveSent({img2}, SampleWebhook)
        Check("キュー外成功で残留項目を除去する",
              removed = 1 AndAlso q2.Snapshot().All(Function(i) i.Id <> esc.Id),
              "removed=" & removed)
        Check("別送信先の成功では消えない",
              q2.RemoveSent({img1}, SampleWebhook & "x") = 0, "other destination kept")

        ' --- プロファイル旧形式: 平文 WebhookUrl フィールド (混在) の移行 ---
        Dim mixedPath As String = Path.Combine(tempRoot, "MixedProfiles.json")
        Dim protectedSample As String = WebhookSecretProtector.Protect(SampleWebhook)
        File.WriteAllText(mixedPath,
            "[{""Name"":""新"",""Rows"":[{""OnOff"":true,""ServerName"":""a"",""WebhookUrlProtected"":""" &
            protectedSample & """}]}," &
            "{""Name"":""旧"",""Rows"":[{""OnOff"":true,""ServerName"":""b"",""WebhookUrl"":""" &
            SampleWebhook & """}]}]")
        Dim mixed As New SendProfileStore(mixedPath)
        mixed.Load()
        Check("混在した旧平文フィールドを読める",
              mixed.Find("旧") IsNot Nothing AndAlso
              mixed.Find("旧").Rows(0).WebhookUrl = SampleWebhook, "legacy field read")
        Check("混在でも移行が必要と判定する", mixed.MigrationNeeded, "migration needed")
        mixed.Save()
        Check("移行後は平文が残らない",
              Not File.ReadAllText(mixedPath).Contains("SECRET"), "migrated")

        ' --- DPAPI復号失敗: 暗号文が保存で消えない ---
        Dim broken As String = WebhookSecretProtector.ProtectedPrefix &
            Convert.ToBase64String(New Byte() {9, 8, 7, 6, 5})
        Check("復号できない暗号文を判定できる",
              WebhookSecretProtector.IsUndecryptable(broken), "undecryptable")
        Dim brokenPath As String = Path.Combine(tempRoot, "BrokenProfiles.json")
        File.WriteAllText(brokenPath,
            "[{""Name"":""壊"",""Rows"":[{""OnOff"":true,""ServerName"":""s"",""WebhookUrlProtected"":""" &
            broken & """}]}]")
        Dim brokenStore As New SendProfileStore(brokenPath)
        brokenStore.Load()
        brokenStore.Save()
        Check("復号失敗でも暗号文が保持される",
              File.ReadAllText(brokenPath).Contains(broken), "ciphertext kept")

        ' --- 破損設定: 退避コピーが残り、上書きで消えない ---
        Dim corruptPath As String = Path.Combine(tempRoot, "CorruptQueue.json")
        File.WriteAllText(corruptPath, "{ this is not json ]")
        Dim corruptQueue As New PersistentRetryQueue(corruptPath)
        corruptQueue.Load()
        Dim backups = Directory.GetFiles(tempRoot, "CorruptQueue.json.corrupt-*")
        Check("破損キューは空として読める", corruptQueue.Count = 0, "empty")
        Check("破損ファイルが退避される",
              backups.Length = 1 AndAlso
              File.ReadAllText(backups(0)).Contains("not json"), "backup kept")
        corruptQueue.Enqueue(img1, "WorldA", "server1", SampleWebhook, retryable, now)
        Check("保存後も退避コピーが残る",
              File.Exists(backups(0)) AndAlso
              File.ReadAllText(backups(0)).Contains("not json"), "backup survives save")

        Dim corruptProfilePath As String = Path.Combine(tempRoot, "CorruptProfiles.json")
        File.WriteAllText(corruptProfilePath, "[[[")
        Dim corruptStore As New SendProfileStore(corruptProfilePath)
        corruptStore.Load()
        Check("破損プロファイルも退避される",
              Directory.GetFiles(tempRoot, "CorruptProfiles.json.corrupt-*").Length = 1,
              "profile backup")
    End Sub

    ''' <summary>
    ''' hub291: Discord上限 (10MB) を超える合成画像で、既定上限の Prepare が
    ''' 上限以下へ変換し、原画ファイルを変更しないことを確認する。
    ''' </summary>
    Private Sub TestImagePreparerOversized(tempRoot As String)
        Dim pngPath As String = Path.Combine(tempRoot, "oversized.png")
        Dim random As New Random(1234)
        Using bitmap As New Bitmap(2560, 1920)
            ' 1px単位のノイズにする (2x2ブロックだとPNG圧縮が効いて上限を超えないため)
            For y As Integer = 0 To bitmap.Height - 1
                For x As Integer = 0 To bitmap.Width - 1
                    bitmap.SetPixel(x, y, Color.FromArgb(random.Next(256), random.Next(256), random.Next(256)))
                Next
            Next
            bitmap.Save(pngPath, ImageFormat.Png)
        End Using

        Dim originalBytes As Byte() = File.ReadAllBytes(pngPath)
        Check("合成画像がDiscord上限を超える",
              originalBytes.LongLength > DiscordImagePreparer.DiscordFileSizeLimitBytes,
              "size=" & originalBytes.LongLength)

        Dim prepared = DiscordImagePreparer.Prepare(pngPath)
        Check("既定上限以下へ変換される",
              prepared.WasConverted AndAlso
              prepared.Bytes.LongLength <= DiscordImagePreparer.DiscordFileSizeLimitBytes,
              $"bytes={prepared.Bytes.LongLength}, q={prepared.Quality}, scale={prepared.Scale}")
        Check("原画ファイルは変更されない",
              File.ReadAllBytes(pngPath).SequenceEqual(originalBytes),
              "original unchanged")
    End Sub

    ''' <summary>
    ''' hub452: 変換は送信時だけの一時変換であり、元ファイル (内容・更新時刻) と
    ''' フォルダ内のファイル一覧が変わらないことを検証する。
    ''' </summary>
    Private Sub TestSendTimeOnlyConversion(tempRoot As String)
        Dim dir As String = Path.Combine(tempRoot, "sendtime")
        Directory.CreateDirectory(dir)
        Dim pngPath As String = Path.Combine(dir, "original.png")
        Dim random As New Random(777)
        Using bitmap As New Bitmap(800, 600)
            For y As Integer = 0 To bitmap.Height - 1 Step 2
                For x As Integer = 0 To bitmap.Width - 1 Step 2
                    Dim c As Color = Color.FromArgb(random.Next(256), random.Next(256), random.Next(256))
                    bitmap.SetPixel(x, y, c)
                    If x + 1 < bitmap.Width Then bitmap.SetPixel(x + 1, y, c)
                    If y + 1 < bitmap.Height Then bitmap.SetPixel(x, y + 1, c)
                    If x + 1 < bitmap.Width AndAlso y + 1 < bitmap.Height Then bitmap.SetPixel(x + 1, y + 1, c)
                Next
            Next
            bitmap.Save(pngPath, ImageFormat.Png)
        End Using
        Dim hashBefore As String = DiscordImagePreparer.ComputeContentHash(File.ReadAllBytes(pngPath))
        Dim writeBefore As DateTime = File.GetLastWriteTimeUtc(pngPath)
        Dim filesBefore = Directory.GetFiles(dir).OrderBy(Function(f) f).ToArray()

        Dim prepared = DiscordImagePreparer.Prepare(pngPath, 100 * 1024, True)
        Check("hub452 変換結果が上限以下",
              prepared.WasConverted AndAlso prepared.Bytes.LongLength <= 100 * 1024,
              "bytes=" & prepared.Bytes.LongLength)
        Check("hub452 変換後も元ファイル不変が検証される",
              prepared.OriginalUnchangedVerified, "verified flag")
        Check("hub452 元ファイルの内容が変わらない",
              DiscordImagePreparer.ComputeContentHash(File.ReadAllBytes(pngPath)) = hashBefore, "hash")
        Check("hub452 元ファイルの更新時刻が変わらない",
              File.GetLastWriteTimeUtc(pngPath) = writeBefore, "mtime")
        Check("hub452 フォルダに一時ファイルが残らない",
              Directory.GetFiles(dir).OrderBy(Function(f) f).SequenceEqual(filesBefore), "no temp files")

        Dim under = DiscordImagePreparer.Prepare(pngPath, 100L * 1024 * 1024, True)
        Check("hub452 未変換経路でも不変が検証される",
              Not under.WasConverted AndAlso under.OriginalUnchangedVerified, "under limit")
        Dim off = DiscordImagePreparer.Prepare(pngPath, 100 * 1024, False)
        Check("hub452 圧縮OFF経路でも不変が検証される",
              Not off.WasConverted AndAlso off.OriginalUnchangedVerified, "off")

        ' 変更検知: 指紋取得後に書き換えたら False になる
        Dim fpHash As String = DiscordImagePreparer.ComputeContentHash(File.ReadAllBytes(pngPath))
        Dim fpLen As Long = New FileInfo(pngPath).Length
        Dim fpTime As DateTime = File.GetLastWriteTimeUtc(pngPath)
        File.AppendAllText(pngPath, "x")
        Check("hub452 変更された元ファイルを検知できる",
              Not DiscordImagePreparer.VerifyOriginalUnchanged(pngPath, fpHash, fpLen, fpTime), "detect change")
    End Sub

    ''' <summary>
    ''' hub467: ワールド名・インスタンス種別での自動振り分け。
    ''' ログ解析・パターン一致・送信先選択・ルール保存 (秘密情報を含まない)。
    ''' </summary>
    Private Sub TestWebhookRouter(tempRoot As String)
        ' --- ログ解析 ---
        Dim logText As String = String.Join(Environment.NewLine, {
            "2026.12.21 10:00:00 Log        -  [Behaviour] Joining wrld_aaaaaaaa-1111-2222-3333-444444444444:12345~hidden(usr_xxxxxxxx)~region(jp)",
            "2026.12.21 10:00:01 Log        -  [Behaviour] Entering Room: Sample World"})
        Check("hub467 ログからワールド名を取る",
              VrChatLogParser.ExtractWorldName(logText) = "Sample World", "world name")
        Check("hub467 ログからFriends+を判定する",
              VrChatLogParser.ExtractInstanceType(logText) = VrChatInstanceType.FriendsPlus, "friends+")
        Check("hub467 タグ無しはPublic",
              VrChatLogParser.ParseInstanceType("wrld_x:99999") = VrChatInstanceType.Public, "public")
        Check("hub467 friendsタグはFriends",
              VrChatLogParser.ParseInstanceType("wrld_x:1~friends(usr_a)") = VrChatInstanceType.Friends, "friends")
        Check("hub467 privateのみはInvite",
              VrChatLogParser.ParseInstanceType("wrld_x:1~private(usr_a)") = VrChatInstanceType.Invite, "invite")
        Check("hub467 canRequestInvite付きはInvite+",
              VrChatLogParser.ParseInstanceType("wrld_x:1~private(usr_a)~canRequestInvite") = VrChatInstanceType.InvitePlus, "invite+")
        Check("hub467 group publicはGroupPublic",
              VrChatLogParser.ParseInstanceType("wrld_x:1~group(grp_a)~groupAccessType(public)") = VrChatInstanceType.GroupPublic, "group public")
        Check("hub467 空文字はUnknown",
              VrChatLogParser.ParseInstanceType("") = VrChatInstanceType.Unknown, "unknown")

        ' --- パターン一致 ---
        Check("hub467 パターンは完全一致",
              WebhookRouter.MatchesWorldPattern("Sample World", "Sample World"), "exact")
        Check("hub467 パターンはワイルドカード一致",
              WebhookRouter.MatchesWorldPattern("Sample*", "Sample World") AndAlso
              WebhookRouter.MatchesWorldPattern("*World", "Sample World") AndAlso
              Not WebhookRouter.MatchesWorldPattern("Other*", "Sample World"), "wildcard")
        Check("hub467 パターンは大文字小文字不問・空は全一致",
              WebhookRouter.MatchesWorldPattern("sample world", "Sample World") AndAlso
              WebhookRouter.MatchesWorldPattern("", "Anything"), "case/empty")

        ' --- 送信先選択 ---
        Dim dests As New List(Of SendDestination) From {
            New SendDestination With {.ServerName = "all", .WebhookUrl = SampleWebhook},
            New SendDestination With {.ServerName = "friends-only", .WebhookUrl = SampleWebhook},
            New SendDestination With {.ServerName = "sample-world", .WebhookUrl = SampleWebhook}}
        Dim rules As New List(Of RoutingRule) From {
            New RoutingRule With {.DestinationName = "friends-only", .InstanceType = "FriendsPlus"},
            New RoutingRule With {.DestinationName = "sample-world", .WorldNamePattern = "Sample*"}}
        Dim selPublic = WebhookRouter.SelectDestinations(dests, rules, "Sample World", VrChatInstanceType.Public)
        Check("hub467 Publicでは常時先+ワールド一致先のみ",
              selPublic.Count = 2 AndAlso selPublic.Any(Function(d) d.ServerName = "all") AndAlso
              selPublic.Any(Function(d) d.ServerName = "sample-world"), "count=" & selPublic.Count)
        Dim selFriends = WebhookRouter.SelectDestinations(dests, rules, "Other World", VrChatInstanceType.FriendsPlus)
        Check("hub467 Friends+では常時先+種別一致先のみ",
              selFriends.Count = 2 AndAlso selFriends.Any(Function(d) d.ServerName = "friends-only") AndAlso
              Not selFriends.Any(Function(d) d.ServerName = "sample-world"), "count=" & selFriends.Count)
        Dim selNone = WebhookRouter.SelectDestinations(dests, rules, "Other World", VrChatInstanceType.Invite)
        Check("hub467 ルール不一致先は除外され常時先は残る",
              selNone.Count = 1 AndAlso selNone(0).ServerName = "all", "count=" & selNone.Count)

        ' --- ルール保存: 往復・秘密情報を含まない・破損退避 ---
        Dim storePath As String = Path.Combine(tempRoot, "RoutingRules.json")
        Dim store As New RoutingRuleStore(storePath)
        store.Add(New RoutingRule With {.DestinationName = "friends-only", .InstanceType = "FriendsPlus"})
        Dim fileText As String = File.ReadAllText(storePath)
        Check("hub467 ルールファイルにURLが含まれない",
              Not fileText.Contains("discord.com") AndAlso Not fileText.Contains("SECRET"), "no secrets")
        Dim reloaded As New RoutingRuleStore(storePath)
        reloaded.Load()
        Check("hub467 ルールを読み戻せる",
              reloaded.Snapshot().Count = 1 AndAlso reloaded.Snapshot()(0).DestinationName = "friends-only", "reload")
        File.WriteAllText(storePath, "{ broken ]")
        Dim brokenStore As New RoutingRuleStore(storePath)
        brokenStore.Load()
        Check("hub467 破損ルールは退避して空になる",
              brokenStore.Snapshot().Count = 0 AndAlso
              Directory.GetFiles(tempRoot, "RoutingRules.json.corrupt-*").Length = 1, "corrupt backup")
    End Sub
    ''' <summary>
    ''' Codexレビュー指摘1: 遅延送信は撮影時点のルーティング文脈
    ''' (ワールド名・ロケーション・インスタンス種別) を予約時に保持し、
    ''' 期限到来時にその文脈がそのまま取り出せること。
    ''' </summary>
    Private Sub TestDelayedRoutingContext()
        Dim scheduler As New DelayedSendScheduler()
        Dim now As DateTime = DateTime.UtcNow
        Dim ctx = VrChatLogParser.ParseRoutingContext(String.Join(Environment.NewLine, {
            "2026.12.21 10:00:00 Log        -  [Behaviour] Joining wrld_aaaaaaaa:12345~friends(usr_x)~region(jp)",
            "2026.12.21 10:00:01 Log        -  [Behaviour] Entering Room: Capture World"}))
        Check("文脈パースでワールド/種別/ロケーションが揃う",
              ctx.WorldName = "Capture World" AndAlso ctx.InstanceType = VrChatInstanceType.Friends AndAlso
              ctx.LocationString.Contains("~friends("), "parsed context")
        Dim pending = scheduler.Schedule("C:\pics\ctx.png", 5, now,
                                         ctx.WorldName, ctx.LocationString, ctx.InstanceType)
        Check("遅延予約が撮影時点の文脈を保持する",
              pending.WorldName = "Capture World" AndAlso pending.InstanceType = VrChatInstanceType.Friends AndAlso
              pending.LocationString = ctx.LocationString, "context stored")
        Dim dup = scheduler.Schedule("C:\pics\ctx.png", 5, now, "Other World", "", VrChatInstanceType.Public)
        Check("二重予約では先の文脈が保持される",
              dup.Id = pending.Id AndAlso dup.WorldName = "Capture World", "first context wins")
        Dim due = scheduler.TakeDue(now.AddSeconds(10))
        Check("期限到来時も文脈がそのまま取り出せる",
              due.Count = 1 AndAlso due(0).WorldName = "Capture World" AndAlso
              due(0).InstanceType = VrChatInstanceType.Friends, "context at due")
        Dim plain = scheduler.Schedule("C:\pics\plain.png", 5, now)
        Check("文脈なし予約は空/Unknownになる",
              plain.WorldName = "" AndAlso plain.InstanceType = VrChatInstanceType.Unknown, "empty context")
    End Sub

    ''' <summary>
    ''' Codexレビュー指摘2: ワールド名未解決の写真は全送信先へキュー投入せず
    ''' 「ルーティング保留」として1件だけ保持すること。再送時の送信先決定は
    ''' ワールド名が解決できた場合のみルール評価で行い、未解決なら送信先を
    ''' 決めない (False) こと。保留項目は自動再送対象外であること。
    ''' </summary>
    Private Sub TestRoutingPendingQueue(tempRoot As String)
        Dim now As DateTime = DateTime.UtcNow
        Dim imagePath As String = Path.Combine(tempRoot, "pending.png")
        File.WriteAllBytes(imagePath, New Byte() {9, 9, 9})
        Dim queuePath As String = Path.Combine(tempRoot, "PendingQueue.json")
        Dim queue As New PersistentRetryQueue(queuePath)
        Dim needsConfirm = SendResult.FromHttpStatus(HttpStatusCode.InternalServerError)
        Dim item = queue.EnqueueRoutingPending(imagePath, needsConfirm,
                                               "wrld_x:1~hidden(usr_a)", "FriendsPlus", now)
        Check("保留は送信先なしで1件だけ入る",
              queue.Count = 1 AndAlso item.RoutingPending AndAlso item.ServerName = "" AndAlso
              item.WebhookUrl = "", "single pending item")
        Check("保留は要確認で自動再送されない",
              item.Kind = SendFailureKind.NeedsConfirmation AndAlso Not item.IsAutoRetryable AndAlso
              queue.DueItems(now.AddHours(2)).Count = 0, "not auto retryable")
        Check("保留ファイルにWebhook平文が残らない",
              Not File.ReadAllText(queuePath).Contains("SECRET"), "no webhook stored")
        Dim dup = queue.EnqueueRoutingPending(imagePath, needsConfirm, "", "", now)
        Check("同じ写真の保留は二重に入らない",
              queue.Count = 1 AndAlso dup.Id = item.Id, "dedup")
        Check("保留の文脈 (ロケーション/種別) が保持される",
              item.LocationString.Contains("~hidden(") AndAlso item.InstanceTypeName = "FriendsPlus",
              "context stored")
        Dim reloaded As New PersistentRetryQueue(queuePath)
        reloaded.Load()
        Check("保留が再起動後も残る",
              reloaded.Count = 1 AndAlso reloaded.Snapshot()(0).RoutingPending, "persisted")

        ' 再送時の送信先決定: 未解決なら決めない、解決できればルール評価する
        Dim dests As New List(Of SendDestination) From {
            New SendDestination With {.ServerName = "all", .WebhookUrl = SampleWebhook},
            New SendDestination With {.ServerName = "friends-only", .WebhookUrl = SampleWebhook}}
        Dim rules As New List(Of RoutingRule) From {
            New RoutingRule With {.DestinationName = "friends-only", .InstanceType = "FriendsPlus"}}
        Dim selected As List(Of SendDestination) = Nothing
        Dim resolvedOk = WebhookRouter.TrySelectRoutingPendingDestinations(
            dests, rules, "", VrChatInstanceType.Unknown, selected)
        Check("未解決なら送信先を決めない (全送信先へ送らない)",
              Not resolvedOk AndAlso selected.Count = 0, "unresolved keeps pending")
        resolvedOk = WebhookRouter.TrySelectRoutingPendingDestinations(
            dests, rules, "Capture World", VrChatInstanceType.Public, selected)
        Check("解決時はルール評価で送信先を絞る (Publicでは種別先を除く)",
              resolvedOk AndAlso selected.Count = 1 AndAlso selected(0).ServerName = "all",
              "resolved filtered")
        resolvedOk = WebhookRouter.TrySelectRoutingPendingDestinations(
            dests, rules, "Capture World", VrChatInstanceType.FriendsPlus, selected)
        Check("解決時は種別一致先も選ばれる",
              resolvedOk AndAlso selected.Count = 2, "resolved includes matched")
    End Sub

    ''' <summary>送信前プレビュー/一時保留 (hub483)。実送信はしない。</summary>
    Private Sub TestSendPreviewQueue()
        Dim queue As New SendPreviewQueue()
        Check("既定は自動送信モード", Not queue.RequiresConfirmation, "default AutoSend")
        Dim a = queue.Add("C:\dummy\VRChat_2026-12-22_1.png", "World A")
        Dim b = queue.Add("C:\dummy\VRChat_2026-12-22_2.png", "World B")
        Dim c = queue.Add("C:\dummy\VRChat_2026-12-22_3.png", "")
        Check("プレビュー追加3件", queue.Count = 3, "count=3")
        Check("自動送信モードでは確認待ちも送信可", queue.GetSendableItems().Count = 3, "sendable=3")
        Check("表示テキストにワールド名とファイル名",
              a.DisplayText.Contains("World A") AndAlso a.DisplayText.Contains("VRChat_2026-12-22_1.png"),
              "display text")
        Check("ワールド名不明の表示", c.DisplayText.Contains("ワールド名不明"), "unknown world label")

        Check("一時保留できる", queue.Hold(b.Id), "hold")
        Check("保留は送信対象外", queue.GetSendableItems().Count = 2 AndAlso
              queue.CountByStatus(SendPreviewItemStatus.Held) = 1, "held excluded")
        Check("保留を解除できる", queue.Release(b.Id) AndAlso
              queue.GetSendableItems().Count = 3, "released")

        Check("除外できる", queue.Exclude(c.Id), "exclude")
        Check("除外は送信対象外", queue.GetSendableItems().Count = 2, "excluded not sendable")
        Check("除外済みは承認できない", Not queue.Approve(c.Id), "excluded cannot approve")

        queue.Mode = SendConfirmationMode.ConfirmBeforeSend
        Check("確認モードでは承認済みのみ送信可",
              queue.RequiresConfirmation AndAlso queue.GetSendableItems().Count = 0, "confirm mode sendable=0")
        Check("承認できる", queue.Approve(a.Id), "approve")
        Check("承認済みだけ送信対象", queue.GetSendableItems().Count = 1 AndAlso
              queue.GetSendableItems()(0).Id = a.Id, "only approved")
        Check("確認モードでも保留は送信対象外",
              queue.Hold(b.Id) AndAlso queue.GetSendableItems().Count = 1, "held not sendable in confirm mode")

        ' RoutingContext 保持フィールド (hub483): 撮影時点の文脈が項目に残ること
        Dim d = queue.Add("C:\dummy\VRChat_2026-12-22_4.png", "World D", Nothing,
                          "wrld_1234:5678~friends(usr_9999)", "Friends")
        Check("ロケーション文字列を保持する", d.LocationString = "wrld_1234:5678~friends(usr_9999)", "location kept")
        Check("インスタンス種別名を保持する", d.InstanceTypeName = "Friends", "instance type kept")
        Check("確認モードでは Pending は送信対象外", Not queue.GetSendableItems().Contains(d),
              "pending not sendable in confirm mode")
        Check("Approve した項目が送信対象に加わる", queue.Approve(d.Id) AndAlso
              queue.GetSendableItems().Contains(d) AndAlso queue.GetSendableItems().Count = 2,
              "approved becomes sendable")
        queue.RemoveRange(New List(Of SendPreviewItem) From {d})

        queue.RemoveRange(queue.GetSendableItems())
        Check("送信済みを取り除ける", queue.Count = 2 AndAlso queue.Find(a.Id) Is Nothing, "removed sent")
        queue.Clear()
        Check("全消去できる", queue.Count = 0, "cleared")
    End Sub
    ' hub343: 送信済み台帳 (ハッシュ+送信時刻) で再起動後の二重投稿を防ぐ
    Private Sub TestSentLedger(tempRoot As String)
        Dim ledgerPath As String = Path.Combine(tempRoot, "SentLedger.tsv")
        Dim imgA As String = Path.Combine(tempRoot, "shot-a.png")
        Dim imgACopy As String = Path.Combine(tempRoot, "shot-a-copy.png")
        Dim imgB As String = Path.Combine(tempRoot, "shot-b.png")
        File.WriteAllBytes(imgA, New Byte() {10, 20, 30, 40, 50})
        File.Copy(imgA, imgACopy)
        File.WriteAllBytes(imgB, New Byte() {99, 88, 77})

        Dim ledger As New SentLedger(ledgerPath)
        Check("台帳: 未送信ファイルは未送信判定", Not ledger.IsAlreadySent(imgA), "before record")
        Check("台帳: 送信成功を記録できる", ledger.RecordSent(imgA, "Server1"), "record A")
        Check("台帳: 記録後は送信済み判定", ledger.IsAlreadySent(imgA), "after record")
        Check("台帳: 同内容・別名ファイルも送信済み判定 (ハッシュ判定)",
              ledger.IsAlreadySent(imgACopy), "same content, different name")
        Check("台帳: 同じ送信の再記録は冪等 (追記しない)",
              Not ledger.RecordSent(imgA, "Server1"), "idempotent")
        Check("台帳: 別内容ファイルは未送信判定", Not ledger.IsAlreadySent(imgB), "different content")
        Check("台帳: 台帳ファイルは1行だけ", File.ReadAllLines(ledgerPath).Length = 1,
              "lines=" & File.ReadAllLines(ledgerPath).Length)

        ' 再起動を模擬: 新しいインスタンスで台帳を読み直しても判定が維持される
        Dim ledger2 As New SentLedger(ledgerPath)
        ledger2.Load()
        Check("台帳: 再起動後も送信済み判定が残る", ledger2.IsAlreadySent(imgA), "after reload")
        Check("台帳: 読み直し後の件数", ledger2.Count = 1, "count=" & ledger2.Count)
    End Sub

End Module
