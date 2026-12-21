Imports System.IO
Imports System.Net.Http

''' <summary>
''' 自己診断タブ (hub task 309) と Webhook自動振り分けのUI (hub task 304)。
''' UI はコードから追加する (Designer は従来のまま)。
''' 診断結果と振り分けの説明は要件どおり日本語表示。
''' Webhook の到達確認は GET のみで、テスト投稿はしない。
''' </summary>
Partial Class Form1

    Private ReadOnly routingStore As New RoutingRuleStore(
        Path.Combine(PackageStartup.SettingsFolderPath(), "RoutingRules.json"))

    Private diagnosisTabPage As TabPage
    Private lstDiagnosis As ListBox
    Private txtRoutingRules As TextBox
    Private cmbDefaultDestination As ComboBox
    Private _lastDiagnosisItems As New List(Of DiagnosisItem)()

    Friend Sub InitializeDiagnosisAndRouting()
        routingStore.Load()
        BuildDiagnosisTab()
    End Sub

    Private Sub BuildDiagnosisTab()
        diagnosisTabPage = New TabPage() With {
            .Name = "TabPageSelfDiagnosis",
            .Text = "自己診断・振り分け",
            .Padding = New Padding(8),
            .UseVisualStyleBackColor = True}

        Dim root As New TableLayoutPanel() With {
            .ColumnCount = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))

        Dim btnDiagnose As New Button() With {
            .Name = "btnDiagnose", .Text = "自己診断を実行", .AutoSize = True,
            .MinimumSize = New Size(140, 28), .Margin = New Padding(0, 3, 6, 3)}
        AddHandler btnDiagnose.Click, AddressOf BtnDiagnose_Click
        Dim btnCopy As New Button() With {
            .Name = "btnCopyDiagnosis", .Text = "結果をコピー", .AutoSize = True,
            .MinimumSize = New Size(120, 28), .Margin = New Padding(0, 3, 6, 3)}
        AddHandler btnCopy.Click, Sub()
                                      If _lastDiagnosisItems.Count > 0 Then
                                          Clipboard.SetText(SelfDiagnosis.FormatReport(_lastDiagnosisItems))
                                      End If
                                  End Sub
        Dim diagButtons As New FlowLayoutPanel() With {.Dock = DockStyle.Fill, .AutoSize = True}
        diagButtons.Controls.Add(btnDiagnose)
        diagButtons.Controls.Add(btnCopy)

        lstDiagnosis = New ListBox() With {
            .Name = "lstDiagnosis", .Dock = DockStyle.Fill, .Height = 150,
            .Margin = New Padding(0, 3, 0, 3)}
        lstDiagnosis.Items.Add("「自己診断を実行」を押すと、保存先フォルダ・VRChatログ・Webhook接続をまとめて点検します (テスト投稿はしません)。")

        Dim lblRouting As New Label() With {
            .Name = "lblRoutingTitle", .AutoSize = True, .Margin = New Padding(0, 10, 0, 3),
            .Text = "送信先の自動振り分け (ルールが無い場合は従来どおり全送信先へ送信)"}
        Dim lblDefault As New Label() With {
            .Name = "lblDefaultDestination", .AutoSize = True, .Margin = New Padding(0, 3, 0, 3),
            .Text = "既定の送信先 (空欄なら全送信先):"}
        cmbDefaultDestination = New ComboBox() With {
            .Name = "cmbDefaultDestination", .DropDownStyle = ComboBoxStyle.DropDown,
            .Size = New Size(260, 23), .Margin = New Padding(0, 3, 6, 3)}
        cmbDefaultDestination.Text = routingStore.DefaultDestinationName

        Dim lblRules As New Label() With {
            .Name = "lblRoutingRules", .AutoSize = True, .Margin = New Padding(0, 6, 0, 3),
            .Text = "振り分けルール (1行1件: ワールド名キーワード|種別|送信先名。種別は public/friends/private/invite/group、空欄は全種別。送信先名の代わりに「送信しない」も可)"}
        txtRoutingRules = New TextBox() With {
            .Name = "txtRoutingRules", .Multiline = True, .Dock = DockStyle.Fill,
            .Height = 90, .ScrollBars = ScrollBars.Vertical, .Margin = New Padding(0, 3, 0, 3),
            .Text = RoutingRuleStore.RulesToText(routingStore.Rules)}
        Dim btnSaveRules As New Button() With {
            .Name = "btnSaveRoutingRules", .Text = "振り分けルールを保存", .AutoSize = True,
            .MinimumSize = New Size(160, 28), .Margin = New Padding(0, 3, 6, 3)}
        AddHandler btnSaveRules.Click, AddressOf BtnSaveRoutingRules_Click

        Dim controls As Control() = {diagButtons, lstDiagnosis, lblRouting, lblDefault,
                                     cmbDefaultDestination, lblRules, txtRoutingRules, btnSaveRules}
        root.RowCount = controls.Length + 1
        For i As Integer = 0 To controls.Length - 1
            root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            root.Controls.Add(controls(i), 0, i)
        Next
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 100.0F))

        diagnosisTabPage.Controls.Add(root)
        TabControl1.TabPages.Add(diagnosisTabPage)
    End Sub

    Private Async Sub BtnDiagnose_Click(sender As Object, e As EventArgs)
        lstDiagnosis.Items.Clear()
        lstDiagnosis.Items.Add("診断中...")
        Dim items As New List(Of DiagnosisItem)()
        items.Add(SelfDiagnosis.DiagnoseScreenshotFolder(TextBox1.Text.Trim()))
        items.Add(SelfDiagnosis.DiagnoseVrChatLog(PackageStartup.VrChatLogFolderPath()))

        Dim destinations = CollectEnabledDestinations()
        If destinations.Count = 0 Then
            Dim emptyItem As New DiagnosisItem With {
                .Name = "Webhook", .Level = DiagnosisLevel.Fail,
                .Message = "有効な送信先がありません。送信先グリッドでONにしてURLを入力してください。"}
            items.Add(emptyItem)
        Else
            Using client As HttpClient = DiscordHttpClientFactory.CreateClient()
                For Each dest In destinations
                    items.Add(SelfDiagnosis.DiagnoseWebhookFormat(dest.ServerName, dest.WebhookUrl))
                    If SelfDiagnosis.IsValidWebhookUrl(dest.WebhookUrl) Then
                        Dim status = Await SelfDiagnosis.GetWebhookStatusAsync(dest.WebhookUrl, client)
                        items.Add(SelfDiagnosis.DiagnoseWebhookReachability(dest.ServerName, status))
                    End If
                Next
            End Using
        End If

        _lastDiagnosisItems = items
        lstDiagnosis.Items.Clear()
        For Each item In items
            lstDiagnosis.Items.Add(item.ToString())
        Next
        ListBox1.Items.Add(SelfDiagnosis.FormatReport(items).Split(Environment.NewLine).Last())
    End Sub

    Private Sub BtnSaveRoutingRules_Click(sender As Object, e As EventArgs)
        Dim names = CollectEnabledDestinations().Select(Function(d) d.ServerName).ToList()
        Dim validation = WebhookRouting.ValidateNamedDestinations(names)
        If validation <> String.Empty AndAlso names.Count > WebhookRouting.MaxNamedDestinations Then
            MessageBox.Show(validation & " 振り分けで使う送信先は先頭" &
                            WebhookRouting.MaxNamedDestinations.ToString() & "件までを対象にしてください。",
                            "振り分けルール", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        routingStore.Rules = RoutingRuleStore.ParseRulesText(txtRoutingRules.Text)
        routingStore.DefaultDestinationName = cmbDefaultDestination.Text.Trim()
        routingStore.Save()
        ListBox1.Items.Add("振り分けルールを保存しました (" & routingStore.Rules.Count.ToString() & "件)")
    End Sub

    ''' <summary>現在のワールドのインスタンス種別 (最新ログの Joining 行から)。</summary>
    Friend Function ResolveCurrentInstanceType() As String
        Try
            Dim logPath = LatestVrChatLogPath()
            If String.IsNullOrEmpty(logPath) Then Return "unknown"
            Using fs As New FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Using reader As New StreamReader(fs)
                    Dim lines = reader.ReadToEnd().Split(Environment.NewLine)
                    For Each line In lines.Reverse()
                        Dim instanceId = WebhookRouting.ExtractInstanceId(line)
                        If Not String.IsNullOrEmpty(instanceId) Then
                            Return WebhookRouting.ClassifyInstanceType(instanceId)
                        End If
                    Next
                End Using
            End Using
        Catch
        End Try
        Return "unknown"
    End Function

    ''' <summary>振り分け適用後の送信先。ルール未登録なら従来どおり全送信先。</summary>
    Friend Function CollectRoutedDestinations(worldName As String) As List(Of SendDestination)
        Dim all = CollectEnabledDestinations()
        If routingStore.Rules.Count = 0 AndAlso String.IsNullOrWhiteSpace(routingStore.DefaultDestinationName) Then
            Return all
        End If
        Return WebhookRouting.ResolveDestinations(all, routingStore.Rules, worldName,
                                                  ResolveCurrentInstanceType(),
                                                  routingStore.DefaultDestinationName)
    End Function

End Class
