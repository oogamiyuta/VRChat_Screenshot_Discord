Imports System.IO

''' <summary>
''' hub task 309 (自己診断) と 304 (Webhook振り分け) のセルフテスト。
''' 一時フォルダとダミー値のみを使い、実Discordへは一切送信しない。
''' </summary>
Module HubSelfTests

    Private passed As Integer = 0
    Private failed As Integer = 0

    Private Sub Check(name As String, condition As Boolean)
        If condition Then
            passed += 1
            Console.WriteLine("PASS: " & name)
        Else
            failed += 1
            Console.WriteLine("FAIL: " & name)
        End If
    End Sub

    Public Function Run() As (Passed As Integer, Failed As Integer)
        passed = 0 : failed = 0
        Dim tempRoot As String = Path.Combine(Path.GetTempPath(),
            "vsd-hub-selftest-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(tempRoot)
        Try
            TestDiagnosis(tempRoot)
            TestRouting(tempRoot)
        Finally
            Try
                Directory.Delete(tempRoot, True)
            Catch
            End Try
        End Try
        Return (passed, failed)
    End Function

    Private Sub TestDiagnosis(tempRoot As String)
        ' 保存先フォルダ
        Check("診断: 保存先が空なら失敗", SelfDiagnosis.DiagnoseScreenshotFolder("").Level = DiagnosisLevel.Fail)
        Check("診断: 保存先が無ければ失敗",
              SelfDiagnosis.DiagnoseScreenshotFolder(Path.Combine(tempRoot, "missing")).Level = DiagnosisLevel.Fail)
        Dim shotDir = Path.Combine(tempRoot, "shots")
        Directory.CreateDirectory(shotDir)
        File.WriteAllBytes(Path.Combine(shotDir, "a.png"), New Byte() {1})
        Dim folderItem = SelfDiagnosis.DiagnoseScreenshotFolder(shotDir)
        Check("診断: 保存先があれば合格", folderItem.Level = DiagnosisLevel.Pass AndAlso folderItem.Message.Contains("PNG 1件"))

        ' VRChatログ
        Dim logDir = Path.Combine(tempRoot, "logs")
        Check("診断: ログフォルダが無ければ失敗", SelfDiagnosis.DiagnoseVrChatLog(logDir).Level = DiagnosisLevel.Fail)
        Directory.CreateDirectory(logDir)
        Check("診断: ログが無ければ失敗", SelfDiagnosis.DiagnoseVrChatLog(logDir).Level = DiagnosisLevel.Fail)
        Dim logPath = Path.Combine(logDir, "output_log_2026-12-21.txt")
        File.WriteAllText(logPath, "dummy")
        File.SetLastWriteTime(logPath, DateTime.Now)
        Check("診断: 最新ログが新しければ合格", SelfDiagnosis.DiagnoseVrChatLog(logDir).Level = DiagnosisLevel.Pass)
        File.SetLastWriteTime(logPath, DateTime.Now.AddHours(-30))
        Check("診断: ログが古ければ警告", SelfDiagnosis.DiagnoseVrChatLog(logDir).Level = DiagnosisLevel.Warning)
        Check("診断: 最新ログを検出", SelfDiagnosis.FindLatestVrChatLog(logDir) IsNot Nothing)

        ' Webhook形式 (ダミーURL、実在しない)
        Check("診断: Webhook形式OK", SelfDiagnosis.IsValidWebhookUrl("https://discord.com/api/webhooks/123456789012345678/dummy-token_value"))
        Check("診断: Webhook形式NG (http)", Not SelfDiagnosis.IsValidWebhookUrl("http://discord.com/api/webhooks/123/x"))
        Check("診断: Webhook形式NG (別ドメイン)", Not SelfDiagnosis.IsValidWebhookUrl("https://example.com/api/webhooks/123/x"))
        Check("診断: Webhook未入力は失敗", SelfDiagnosis.DiagnoseWebhookFormat("公開用", "").Level = DiagnosisLevel.Fail)
        Check("診断: 到達200は合格", SelfDiagnosis.DiagnoseWebhookReachability("公開用", 200).Level = DiagnosisLevel.Pass)
        Check("診断: 到達404は失敗", SelfDiagnosis.DiagnoseWebhookReachability("公開用", 404).Level = DiagnosisLevel.Fail)
        Check("診断: 到達不明は失敗", SelfDiagnosis.DiagnoseWebhookReachability("公開用", Nothing).Level = DiagnosisLevel.Fail)
        Check("診断: 到達500は警告", SelfDiagnosis.DiagnoseWebhookReachability("公開用", 500).Level = DiagnosisLevel.Warning)

        ' レポート整形
        Dim report = SelfDiagnosis.FormatReport(New List(Of DiagnosisItem) From {folderItem}, New DateTime(2026, 12, 21, 10, 0, 0))
        Check("診断: レポートに合格とまとめ", report.Contains("[合格]") AndAlso report.Contains("まとめ: 失敗 0件"))
    End Sub

    Private Sub TestRouting(tempRoot As String)
        ' インスタンス種別
        Check("振り分け: public判定", WebhookRouting.ClassifyInstanceType("wrld_aaa:12345~public(usr_x)") = "public")
        Check("振り分け: friends判定", WebhookRouting.ClassifyInstanceType("wrld_aaa:12345~friends(usr_x)") = "friends")
        Check("振り分け: private判定", WebhookRouting.ClassifyInstanceType("wrld_aaa:12345~private(usr_x)") = "private")
        Check("振り分け: hidden判定はprivate", WebhookRouting.ClassifyInstanceType("wrld_aaa:12345~hidden(usr_x)") = "private")
        Check("振り分け: group判定", WebhookRouting.ClassifyInstanceType("wrld_aaa:12345~group(grp_x)") = "group")
        Check("振り分け: Joining行から抽出",
              WebhookRouting.ExtractInstanceId("2026.12.21 Joining wrld_aaa:12345~public(usr_x)") = "wrld_aaa:12345~public(usr_x)")
        Check("振り分け: 無関係な行は空", WebhookRouting.ExtractInstanceId("hello world") = "")

        Dim dests As New List(Of SendDestination) From {
            New SendDestination With {.ServerName = "公開用", .WebhookUrl = "https://discord.com/api/webhooks/111/dummy1"},
            New SendDestination With {.ServerName = "友人用", .WebhookUrl = "https://discord.com/api/webhooks/222/dummy2"}}

        ' ルールなし: 従来どおり全件、既定指定があればその1件
        Check("振り分け: ルールなしは全件", WebhookRouting.ResolveDestinations(dests, New List(Of RoutingRule)(), "あるワールド", "public").Count = 2)
        Dim withDefault = WebhookRouting.ResolveDestinations(dests, New List(Of RoutingRule)(), "あるワールド", "public", "友人用")
        Check("振り分け: 既定送信先が優先", withDefault.Count = 1 AndAlso withDefault(0).ServerName = "友人用")

        ' キーワード一致で切替
        Dim rules As New List(Of RoutingRule) From {
            New RoutingRule With {.WorldKeyword = "秘密", .DestinationName = "友人用"}}
        Dim routed = WebhookRouting.ResolveDestinations(dests, rules, "秘密のワールド", "public")
        Check("振り分け: キーワード一致で友人用のみ", routed.Count = 1 AndAlso routed(0).ServerName = "友人用")
        Check("振り分け: キーワード不一致は全件", WebhookRouting.ResolveDestinations(dests, rules, "普通のワールド", "public").Count = 2)

        ' 種別一致 + 送信しない
        Dim suppressRules As New List(Of RoutingRule) From {
            New RoutingRule With {.InstanceType = "private", .Suppress = True}}
        Check("振り分け: privateは送信しない", WebhookRouting.ResolveDestinations(dests, suppressRules, "どこか", "private").Count = 0)
        Check("振り分け: publicは通常送信", WebhookRouting.ResolveDestinations(dests, suppressRules, "どこか", "public").Count = 2)

        ' 参照先が無いルールはフォールバック
        Dim badRules As New List(Of RoutingRule) From {
            New RoutingRule With {.WorldKeyword = "秘密", .DestinationName = "存在しない名前"}}
        Check("振り分け: 参照先なしは全件へフォールバック", WebhookRouting.ResolveDestinations(dests, badRules, "秘密のワールド", "public").Count = 2)

        ' 名前付き送信先の検証 (最大3件)
        Check("振り分け: 3件まではOK", WebhookRouting.ValidateNamedDestinations({"a", "b", "c"}) = "")
        Check("振り分け: 4件は超過", WebhookRouting.ValidateNamedDestinations({"a", "b", "c", "d"}) <> "")
        Check("振り分け: 名前重複はNG", WebhookRouting.ValidateNamedDestinations({"a", "A"}) <> "")

        ' ルールの永続化とテキスト往復 (URLは保存されない)
        Dim storePath = Path.Combine(tempRoot, "RoutingRules.json")
        Dim store As New RoutingRuleStore(storePath)
        store.Rules = rules
        store.DefaultDestinationName = "友人用"
        store.Save()
        Dim loaded As New RoutingRuleStore(storePath)
        loaded.Load()
        Check("振り分け: ルール保存と読み戻し", loaded.Rules.Count = 1 AndAlso loaded.Rules(0).WorldKeyword = "秘密" AndAlso loaded.DefaultDestinationName = "友人用")
        Check("振り分け: 保存ファイルにURLが含まれない", Not File.ReadAllText(storePath).Contains("discord.com"))
        Dim parsed = RoutingRuleStore.ParseRulesText("秘密の部屋|private|送信しない" & Environment.NewLine & "# コメント" & Environment.NewLine & "公開|public|公開用")
        Check("振り分け: テキスト解析", parsed.Count = 2 AndAlso parsed(0).Suppress AndAlso parsed(1).DestinationName = "公開用")
        Check("振り分け: テキスト往復", RoutingRuleStore.RulesToText(parsed).Contains("秘密の部屋|private|送信しない"))
        Dim brokenPath = Path.Combine(tempRoot, "broken.json")
        File.WriteAllText(brokenPath, "{broken")
        Dim broken As New RoutingRuleStore(brokenPath)
        broken.Load()
        Check("振り分け: 壊れたルールファイルは空として読む", broken.Rules.Count = 0)
    End Sub

End Module
