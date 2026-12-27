Imports System.ComponentModel
Imports System.IO

''' <summary>
''' 送信コントロール (フリー/プロ共通):
''' - 投稿先プロファイルの保存・切り替え (decision30)
''' - キャンセル猶予付き遅延送信 (decision30)
''' - 永続リトライキューの自動再送・手動再送 (decision15)
''' - Webhook URL の画面マスク表示 (decision25。保存時の DPAPI 暗号化は
'''   Form1 の Load/SaveDataGridView 側)
''' UI はコードから追加する (Designer は従来のまま)。
''' </summary>
Partial Class Form1

    ' フィールド初期化順に依存しないよう appDataPath ではなく直接取得する
    Private ReadOnly retryQueue As New PersistentRetryQueue(
        Path.Combine(PackageStartup.SettingsFolderPath(), "RetryQueue.json"))
    Private ReadOnly profileStore As New SendProfileStore(
        Path.Combine(PackageStartup.SettingsFolderPath(), "SendProfiles.json"))
    Private ReadOnly delayedScheduler As New DelayedSendScheduler()
    Private ReadOnly routingStore As New RoutingRuleStore(
        Path.Combine(PackageStartup.SettingsFolderPath(), "RoutingRules.json"))
    Private ReadOnly sentLedger As New SentLedger(
        Path.Combine(PackageStartup.SettingsFolderPath(), "SentLedger.tsv"))

    Private sendControlTabPage As TabPage
    Private sendControlRoot As TableLayoutPanel
    Private cmbProfile As ComboBox
    Private txtProfileName As TextBox
    Private btnProfileApply As Button
    Private btnProfileSave As Button
    Private btnProfileDelete As Button
    Private numDelaySeconds As NumericUpDown
    Private chkConfirmBeforeSend As CheckBox
    ''' <summary>送信前プレビュー/一時保留の管理 (hub483)。土台ロジックは SendPreviewQueue。</summary>
    Private ReadOnly sendPreviewQueue As New SendPreviewQueue()
    Private lstSendPreview As ListBox
    Private picSendPreview As PictureBox
    Private btnPreviewSend As Button
    Private btnPreviewHold As Button
    Private btnPreviewExclude As Button
    Private btnPreviewRelease As Button
    Private lstPendingSends As ListBox
    Private btnCancelPending As Button
    Private lstRetryQueue As ListBox
    Private lblQueueCount As Label
    Private btnManualResend As Button
    Private btnClearQueue As Button
    Private cmbRouteDestination As ComboBox
    Private txtRouteWorld As TextBox
    Private cmbRouteInstance As ComboBox
    Private btnRouteAdd As Button
    Private btnRouteDelete As Button
    Private lstRoutingRules As ListBox
    Private sendControlTimer As System.Windows.Forms.Timer
    Private queueProcessing As Boolean = False

    ''' <summary>遅延送信の猶予秒数 (0 = 即時送信)。設定へ保存される。</summary>
    <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Friend Property DelaySeconds As Integer
        Get
            If numDelaySeconds Is Nothing Then Return 0
            Return CInt(numDelaySeconds.Value)
        End Get
        Set(value As Integer)
            If numDelaySeconds IsNot Nothing Then
                numDelaySeconds.Value = Math.Max(0, Math.Min(600, value))
            End If
        End Set
    End Property

    ''' <summary>送信前にプレビューで確認するか (hub483)。設定へ保存される。</summary>
    <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Friend Property ConfirmBeforeSend As Boolean
        Get
            If chkConfirmBeforeSend Is Nothing Then Return False
            Return chkConfirmBeforeSend.Checked
        End Get
        Set(value As Boolean)
            If chkConfirmBeforeSend IsNot Nothing Then
                chkConfirmBeforeSend.Checked = value
            End If
        End Set
    End Property

    ''' <summary>チェック状態を SendPreviewQueue の確認モードへ反映する (hub483)。</summary>
    Private Sub ApplyConfirmationMode()
        sendPreviewQueue.Mode = If(ConfirmBeforeSend,
                                   SendConfirmationMode.ConfirmBeforeSend,
                                   SendConfirmationMode.AutoSend)
    End Sub

    ' ------------------------------------------------------------------
    ' 初期化 (Form1_Load から呼ぶ)
    ' ------------------------------------------------------------------
    Friend Sub InitializeSendControl()
        BuildSendControlTab()

        retryQueue.Load()
        sentLedger.Load()
        routingStore.Load()
        profileStore.Load()
        If profileStore.MigrationNeeded Then
            ' 平文で保存されていたプロファイルを DPAPI 暗号化へ移行
            profileStore.Save()
        End If
        RefreshProfileCombo()
        RefreshPendingUI()
        RefreshQueueUI()
        RefreshSendPreviewUI()

        Dim delaySetting As String = config.AppSettings.Settings("DelaySeconds")?.Value
        Dim delayValue As Integer = 0
        If Integer.TryParse(delaySetting, delayValue) Then
            DelaySeconds = delayValue
        End If
        AddHandler numDelaySeconds.ValueChanged,
            Sub() SaveSettings("DelaySeconds", DelaySeconds.ToString())

        ' 送信前プレビュー (hub483): 設定で「従来通り自動送信 / 確認してから送信」を選ぶ
        Dim confirmSetting As String = config.AppSettings.Settings("ConfirmBeforeSend")?.Value
        Dim confirmValue As Boolean = False
        If Boolean.TryParse(confirmSetting, confirmValue) AndAlso chkConfirmBeforeSend IsNot Nothing Then
            chkConfirmBeforeSend.Checked = confirmValue
        End If
        ApplyConfirmationMode()
        AddHandler chkConfirmBeforeSend.CheckedChanged,
            Sub()
                ApplyConfirmationMode()
                SaveSettings("ConfirmBeforeSend", chkConfirmBeforeSend.Checked.ToString())
            End Sub

        ' Webhook URL のマスク表示 (decision25)
        AddHandler DataGridView1.CellFormatting, AddressOf GridCellFormatting_MaskWebhook
        AddHandler DataGridView1.EditingControlShowing, AddressOf GridEditingControlShowing_MaskWebhook

        ' 送信コントロールタブを開くたびに振り分け先候補 (グリッドのサーバー名) を更新
        AddHandler TabControl1.SelectedIndexChanged, Sub() RefreshRoutingUI()

        ' 遅延送信の期限確認と、リトライキューの自動再送を定期実行
        sendControlTimer = New System.Windows.Forms.Timer() With {.Interval = 1000}
        AddHandler sendControlTimer.Tick, AddressOf SendControlTimer_Tick
        sendControlTimer.Start()
    End Sub

    Friend Sub ShutdownSendControl()
        If sendControlTimer IsNot Nothing Then
            sendControlTimer.Stop()
            sendControlTimer.Dispose()
        End If
    End Sub

    Private Sub BuildSendControlTab()
        sendControlTabPage = New TabPage() With {
            .Name = "TabPageSendControl",
            .Padding = New Padding(8),
            .AutoScroll = True,
            .UseVisualStyleBackColor = True}

        ' Codexレビュー指摘対応: 既定サイズ (700x360) では全行の合計高さが
        ' タブ表示領域を超え、末尾のルーティング編集行へ届かなかった。
        ' タブを AutoScroll にし、ルートは内容サイズで上詰め (AutoSize +
        ' Dock Top) にして、既定サイズでもスクロールで全行へ到達できるようにする。
        ' あわせてフォーム最小サイズ計算 (Form1.OptimizeLayoutForCurrentLanguage)
        ' にもこのタブの希望サイズを含める。
        Dim root As New TableLayoutPanel() With {
            .ColumnCount = 1, .Dock = DockStyle.Top, .AutoSize = True,
            .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Margin = New Padding(0)}
        sendControlRoot = root
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))

        ' --- プロファイル ---
        Dim lblProfile As New Label() With {
            .Name = "lblProfile", .AutoSize = True, .Margin = New Padding(0, 3, 0, 3)}
        cmbProfile = New ComboBox() With {
            .Name = "cmbProfile", .DropDownStyle = ComboBoxStyle.DropDownList,
            .Size = New Size(260, 23), .Margin = New Padding(0, 3, 6, 3)}
        btnProfileApply = MakeButton("btnProfileApply", AddressOf BtnProfileApply_Click)
        btnProfileDelete = MakeButton("btnProfileDelete", AddressOf BtnProfileDelete_Click)
        Dim profileSelectRow = MakeRow(cmbProfile, btnProfileApply, btnProfileDelete)

        Dim lblProfileName As New Label() With {
            .Name = "lblProfileName", .AutoSize = True, .Margin = New Padding(0, 9, 0, 3)}
        txtProfileName = New TextBox() With {
            .Name = "txtProfileName", .Size = New Size(260, 23), .Margin = New Padding(0, 3, 6, 3)}
        btnProfileSave = MakeButton("btnProfileSave", AddressOf BtnProfileSave_Click)
        Dim profileSaveRow = MakeRow(txtProfileName, btnProfileSave)

        ' --- 遅延送信 ---
        Dim lblDelay As New Label() With {
            .Name = "lblDelaySeconds", .AutoSize = True, .Margin = New Padding(0, 9, 6, 3)}
        numDelaySeconds = New NumericUpDown() With {
            .Name = "numDelaySeconds", .Minimum = 0, .Maximum = 600,
            .Size = New Size(80, 23), .Margin = New Padding(0, 3, 0, 3)}
        Dim delayRow = MakeRow(lblDelay, numDelaySeconds)

        ' --- 送信前プレビュー (hub483) ---
        Dim lblPreview As New Label() With {
            .Name = "lblSendPreview", .AutoSize = True, .Margin = New Padding(0, 9, 6, 3)}
        chkConfirmBeforeSend = New CheckBox() With {
            .Name = "chkConfirmBeforeSend", .AutoSize = True, .Margin = New Padding(0, 3, 6, 3)}
        Dim previewRow = MakeRow(lblPreview, chkConfirmBeforeSend)

        ' --- 送信前プレビュー一覧 (hub483): 確認モードで保留された画像の確認・送信 ---
        Dim lblPreviewList As New Label() With {
            .Name = "lblSendPreviewList", .AutoSize = True, .Margin = New Padding(0, 9, 0, 3)}
        lstSendPreview = New ListBox() With {
            .Name = "lstSendPreview", .Dock = DockStyle.Fill,
            .Height = 90, .Margin = New Padding(0, 3, 6, 0),
            .DisplayMember = "DisplayText"}
        AddHandler lstSendPreview.SelectedIndexChanged, AddressOf LstSendPreview_SelectedIndexChanged
        picSendPreview = New PictureBox() With {
            .Name = "picSendPreview", .Size = New Size(160, 90),
            .SizeMode = PictureBoxSizeMode.Zoom,
            .BorderStyle = BorderStyle.FixedSingle,
            .Margin = New Padding(0, 3, 6, 3)}
        btnPreviewSend = MakeButton("btnPreviewSend", AddressOf BtnPreviewSend_Click)
        btnPreviewHold = MakeButton("btnPreviewHold", AddressOf BtnPreviewHold_Click)
        btnPreviewExclude = MakeButton("btnPreviewExclude", AddressOf BtnPreviewExclude_Click)
        btnPreviewRelease = MakeButton("btnPreviewRelease", AddressOf BtnPreviewRelease_Click)
        Dim previewSide As New TableLayoutPanel() With {
            .ColumnCount = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        previewSide.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        previewSide.Controls.Add(picSendPreview, 0, 0)
        previewSide.Controls.Add(btnPreviewSend, 0, 1)
        previewSide.Controls.Add(btnPreviewHold, 0, 2)
        previewSide.Controls.Add(btnPreviewExclude, 0, 3)
        previewSide.Controls.Add(btnPreviewRelease, 0, 4)
        Dim previewListRow = MakeListRow(lstSendPreview, previewSide)

        Dim lblPending As New Label() With {
            .Name = "lblPendingTitle", .AutoSize = True, .Margin = New Padding(0, 9, 0, 3)}
        lstPendingSends = New ListBox() With {
            .Name = "lstPendingSends", .Dock = DockStyle.Fill,
            .Height = 60, .Margin = New Padding(0, 3, 6, 0)}
        btnCancelPending = MakeButton("btnCancelPending", AddressOf BtnCancelPending_Click)
        Dim pendingRow = MakeListRow(lstPendingSends, btnCancelPending)

        ' --- リトライキュー ---
        Dim lblQueueTitle As New Label() With {
            .Name = "lblQueueTitle", .AutoSize = True, .Margin = New Padding(0, 9, 0, 3)}
        lblQueueCount = New Label() With {
            .Name = "lblQueueCount", .AutoSize = True, .Margin = New Padding(0, 3, 0, 3)}
        lstRetryQueue = New ListBox() With {
            .Name = "lstRetryQueue", .Dock = DockStyle.Fill,
            .Height = 80, .Margin = New Padding(0, 3, 6, 0)}
        btnManualResend = MakeButton("btnManualResend", AddressOf BtnManualResend_Click)
        btnClearQueue = MakeButton("btnClearQueue", AddressOf BtnClearQueue_Click)
        Dim queueButtons As New TableLayoutPanel() With {
            .ColumnCount = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        queueButtons.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        queueButtons.Controls.Add(btnManualResend, 0, 0)
        queueButtons.Controls.Add(btnClearQueue, 0, 1)
        Dim queueRow = MakeListRow(lstRetryQueue, queueButtons)

        ' --- 振り分けルール (hub467) ---
        Dim lblRouting As New Label() With {
            .Name = "lblRouting", .AutoSize = True, .Margin = New Padding(0, 9, 0, 3)}
        cmbRouteDestination = New ComboBox() With {
            .Name = "cmbRouteDestination", .DropDownStyle = ComboBoxStyle.DropDown,
            .Size = New Size(160, 23), .Margin = New Padding(0, 3, 6, 3)}
        txtRouteWorld = New TextBox() With {
            .Name = "txtRouteWorld", .Size = New Size(200, 23), .Margin = New Padding(0, 3, 6, 3)}
        cmbRouteInstance = New ComboBox() With {
            .Name = "cmbRouteInstance", .DropDownStyle = ComboBoxStyle.DropDownList,
            .Size = New Size(120, 23), .Margin = New Padding(0, 3, 6, 3)}
        cmbRouteInstance.Items.AddRange(New Object() {"*", "Public", "FriendsPlus", "Friends",
            "InvitePlus", "Invite", "GroupPublic", "GroupPlus", "Group"})
        cmbRouteInstance.SelectedIndex = 0
        btnRouteAdd = MakeButton("btnRouteAdd", AddressOf BtnRouteAdd_Click)
        Dim routeEditRow = MakeRow(cmbRouteDestination, txtRouteWorld, cmbRouteInstance, btnRouteAdd)
        lstRoutingRules = New ListBox() With {
            .Name = "lstRoutingRules", .Dock = DockStyle.Fill,
            .Height = 70, .Margin = New Padding(0, 3, 6, 0)}
        btnRouteDelete = MakeButton("btnRouteDelete", AddressOf BtnRouteDelete_Click)
        Dim routeListRow = MakeListRow(lstRoutingRules, btnRouteDelete)

        Dim controls As Control() = {lblProfile, profileSelectRow, lblProfileName, profileSaveRow,
                                     delayRow, previewRow, lblPreviewList, previewListRow, lblPending, pendingRow,
                                     lblQueueTitle, lblQueueCount, queueRow,
                                     lblRouting, routeEditRow, routeListRow}
        root.RowCount = controls.Length
        For i As Integer = 0 To controls.Length - 1
            root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            root.Controls.Add(controls(i), 0, i)
        Next

        sendControlTabPage.Controls.Add(root)
        TabControl1.TabPages.Add(sendControlTabPage)
        RefreshSendControlTexts()
    End Sub

    Private Function MakeButton(name As String, handler As EventHandler) As Button
        Dim button As New Button() With {
            .Name = name, .AutoSize = True,
            .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .MinimumSize = New Size(90, 25),
            .Margin = New Padding(0, 3, 6, 3),
            .UseVisualStyleBackColor = True}
        AddHandler button.Click, handler
        Return button
    End Function

    Private Function MakeRow(ParamArray controls As Control()) As TableLayoutPanel
        Dim row As New TableLayoutPanel() With {
            .ColumnCount = controls.Length, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        For i As Integer = 0 To controls.Length - 1
            row.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            controls(i).Anchor = AnchorStyles.Left
            row.Controls.Add(controls(i), i, 0)
        Next
        row.RowCount = 1
        row.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Return row
    End Function

    Private Function MakeListRow(list As ListBox, side As Control) As TableLayoutPanel
        Dim row As New TableLayoutPanel() With {
            .ColumnCount = 2, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        row.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        row.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        row.Controls.Add(list, 0, 0)
        row.Controls.Add(side, 1, 0)
        row.RowCount = 1
        row.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Return row
    End Function

    Friend Sub RefreshSendControlTexts()
        If sendControlTabPage Is Nothing Then Return
        sendControlTabPage.Text = GetLocalizedString("SendControlTabTitle")
        SetLabelText("lblProfile", "ProfileLabel")
        SetLabelText("lblProfileName", "ProfileNameLabel")
        SetLabelText("lblDelaySeconds", "DelaySecondsLabel")
        SetLabelText("lblSendPreview", "SendPreviewLabel")
        If chkConfirmBeforeSend IsNot Nothing Then chkConfirmBeforeSend.Text = GetLocalizedString("ConfirmBeforeSendCheckBox")
        SetLabelText("lblSendPreviewList", "SendPreviewListTitle")
        If btnPreviewSend IsNot Nothing Then btnPreviewSend.Text = GetLocalizedString("SendPreviewSendButton")
        If btnPreviewHold IsNot Nothing Then btnPreviewHold.Text = GetLocalizedString("SendPreviewHoldButton")
        If btnPreviewExclude IsNot Nothing Then btnPreviewExclude.Text = GetLocalizedString("SendPreviewExcludeButton")
        If btnPreviewRelease IsNot Nothing Then btnPreviewRelease.Text = GetLocalizedString("SendPreviewReleaseButton")
        SetLabelText("lblPendingTitle", "PendingSendTitle")
        SetLabelText("lblQueueTitle", "RetryQueueTitle")
        If btnProfileApply IsNot Nothing Then btnProfileApply.Text = GetLocalizedString("ProfileApplyButton")
        If btnProfileSave IsNot Nothing Then btnProfileSave.Text = GetLocalizedString("ProfileSaveButton")
        If btnProfileDelete IsNot Nothing Then btnProfileDelete.Text = GetLocalizedString("ProfileDeleteButton")
        If btnCancelPending IsNot Nothing Then btnCancelPending.Text = GetLocalizedString("CancelPendingButton")
        If btnManualResend IsNot Nothing Then btnManualResend.Text = GetLocalizedString("ManualResendButton")
        If btnClearQueue IsNot Nothing Then btnClearQueue.Text = GetLocalizedString("ClearQueueButton")
        SetLabelText("lblRouting", "RoutingSectionTitle")
        If btnRouteAdd IsNot Nothing Then btnRouteAdd.Text = GetLocalizedString("RoutingAddButton")
        If btnRouteDelete IsNot Nothing Then btnRouteDelete.Text = GetLocalizedString("RoutingDeleteButton")
        RefreshQueueUI()
        RefreshRoutingUI()
    End Sub

    Private Sub SetLabelText(controlName As String, resourceKey As String)
        If sendControlTabPage Is Nothing Then Return
        Dim found = sendControlTabPage.Controls.Find(controlName, True)
        If found.Length > 0 Then found(0).Text = GetLocalizedString(resourceKey)
    End Sub

    ' ------------------------------------------------------------------
    ' Webhook URL マスク表示 (decision25)
    ' セル値は平文のまま保持し、表示だけマスクする。編集中は伏せ字入力にし、
    ' 編集開始時に実値を入れるので、既存値を壊さずに編集できる。
    ' ------------------------------------------------------------------
    Private Sub GridCellFormatting_MaskWebhook(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.ColumnIndex < 0 OrElse e.RowIndex < 0 Then Return
        If DataGridView1.Columns(e.ColumnIndex).Name <> "WebHookURL" Then Return
        If e.Value IsNot Nothing Then
            e.Value = WebhookSecretProtector.MaskForDisplay(e.Value.ToString())
            e.FormattingApplied = True
        End If
    End Sub

    Private Sub GridEditingControlShowing_MaskWebhook(sender As Object, e As DataGridViewEditingControlShowingEventArgs)
        Dim textBox = TryCast(e.Control, TextBox)
        If textBox Is Nothing Then Return
        Dim cell = DataGridView1.CurrentCell
        If cell IsNot Nothing AndAlso DataGridView1.Columns(cell.ColumnIndex).Name = "WebHookURL" Then
            textBox.UseSystemPasswordChar = True
            textBox.Text = Convert.ToString(cell.Value)
        Else
            textBox.UseSystemPasswordChar = False
        End If
    End Sub

    ' ------------------------------------------------------------------
    ' 送信ディスパッチ (遅延送信 → ワールド名解決 → 送信先ごとに送信)
    ' ------------------------------------------------------------------
    Friend Async Function DispatchImageAsync(imagePath As String) As Task
        ' 撮影時点のルーティング文脈をここで確定させる (遅延後に現在地で
        ' 判定すると、撮影時と別のインスタンスのルールが適用されうるため)。
        Dim routingContext As RoutingContext = ResolveCurrentRoutingContext()
        If sendPreviewQueue.RequiresConfirmation Then
            ' 確認モード (hub483): 送信も遅延スケジュールもせず、撮影時点の
            ' 文脈ごとプレビューキューへ登録して確認待ちにする。
            sendPreviewQueue.Add(imagePath, routingContext.WorldName, Nothing,
                                 routingContext.LocationString, routingContext.InstanceType.ToString())
            InvokeIfRequired(Sub()
                                 ListBox1.Items.Add(GetLocalizedString("SendPreviewQueuedMessage") &
                                     ": " & Path.GetFileName(imagePath))
                                 RefreshSendPreviewUI()
                             End Sub)
            Return
        End If
        If DelaySeconds > 0 Then
            Dim pending = delayedScheduler.Schedule(imagePath, DelaySeconds, Nothing,
                routingContext.WorldName, routingContext.LocationString, routingContext.InstanceType)
            InvokeIfRequired(Sub()
                                 ListBox1.Items.Add(GetLocalizedString("DelayedSendQueuedMessage") &
                                     ": " & Path.GetFileName(imagePath) & " (" & DelaySeconds & "s)")
                                 RefreshPendingUI()
                             End Sub)
            Return
        End If
        Await SendImageNowAsync(imagePath, routingContext)
    End Function

    Friend Async Function SendImageNowAsync(imagePath As String) As Task
        Await SendImageNowAsync(imagePath, ResolveCurrentRoutingContext())
    End Function

    Friend Async Function SendImageNowAsync(imagePath As String, routingContext As RoutingContext) As Task
        If routingContext Is Nothing Then routingContext = New RoutingContext()
        Dim worldName As String = routingContext.WorldName
        Dim instanceType As VrChatInstanceType = routingContext.InstanceType
        If String.IsNullOrEmpty(worldName) Then
            ' ワールド名未解決時の仕様 (Codexレビュー指摘対応):
            ' 送信先を決めず「ルーティング保留」として1件だけ保持する
            ' (旧仕様の全送信先キュー投入は、再送時にルーティング未評価の
            ' まま全送信先へ送られるため廃止)。再送時にワールド名を解決
            ' できた場合のみルール評価で送信先を決める。解決できない場合は
            ' 送信せず保留のまま残し、手動確認に委ねる (安全側)。
            retryQueue.EnqueueRoutingPending(imagePath,
                New SendResult With {.Success = False, .Kind = SendFailureKind.NeedsConfirmation,
                                     .Message = "WorldNameNotDetected"},
                routingContext.LocationString, instanceType.ToString())
            InvokeIfRequired(Sub()
                                 ListBox1.Items.Add(GetLocalizedString("RetryQueuedMessage") &
                                     ": [RoutingPending] " & Path.GetFileName(imagePath))
                                 RefreshQueueUI()
                             End Sub)
            Return
        End If

        ' hub467: ワールド名・インスタンス種別で送信先を自動振り分け
        ' (ルールの無い送信先は常に対象。URL はログに出さない)
        Dim targets = WebhookRouter.SelectDestinations(
            CollectEnabledDestinations(), routingStore.Snapshot(), worldName, instanceType)
        If targets.Count = 0 Then
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("NoRouteMatchedMessage") &
                ": " & worldName & " [" & instanceType.ToString() & "]"))
            Return
        End If
        InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("RoutedSendMessage").Replace("{0}", targets.Count.ToString()) &
            ": " & worldName & " [" & instanceType.ToString() & "]"))
        For Each dest In targets
            Dim context As New SendContext With {
                .WebhookUrl = dest.WebhookUrl,
                .ServerName = dest.ServerName,
                .WorldName = worldName,
                .InstanceTypeName = instanceType.ToString(),
                .CaptureTime = File.GetCreationTime(imagePath)}
            context.ImagePaths.Add(imagePath)
            Await SendWithQueueAsync(context)
        Next
    End Function

    ''' <summary>最新の VRChat ログからルーティング文脈をまとめて得る。</summary>
    Friend Function ResolveCurrentRoutingContext() As RoutingContext
        Try
            Dim logPath As String = LatestVrChatLogPath()
            If String.IsNullOrEmpty(logPath) OrElse Not File.Exists(logPath) Then
                Return New RoutingContext()
            End If
            Using fs As New FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Using reader As New StreamReader(fs)
                    Return VrChatLogParser.ParseRoutingContext(reader.ReadToEnd())
                End Using
            End Using
        Catch
            Return New RoutingContext()
        End Try
    End Function

    ''' <summary>最新の VRChat ログから現在のインスタンス種別を得る (hub467)。</summary>
    Friend Function ResolveCurrentInstanceType() As VrChatInstanceType
        Try
            Dim logPath As String = LatestVrChatLogPath()
            If String.IsNullOrEmpty(logPath) OrElse Not File.Exists(logPath) Then
                Return VrChatInstanceType.Unknown
            End If
            Using fs As New FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Using reader As New StreamReader(fs)
                    Return VrChatLogParser.ExtractInstanceType(reader.ReadToEnd())
                End Using
            End Using
        Catch
            Return VrChatInstanceType.Unknown
        End Try
    End Function

    ' ------------------------------------------------------------------
    ' 送信前プレビュー UI (hub483)
    ' ------------------------------------------------------------------
    Friend Sub RefreshSendPreviewUI()
        If lstSendPreview Is Nothing Then Return
        Dim selectedId As String = TryCast(lstSendPreview.SelectedItem, SendPreviewItem)?.Id
        lstSendPreview.Items.Clear()
        For Each item In sendPreviewQueue.SnapshotItems()
            lstSendPreview.Items.Add(item)
        Next
        If selectedId IsNot Nothing Then
            For i As Integer = 0 To lstSendPreview.Items.Count - 1
                If CType(lstSendPreview.Items(i), SendPreviewItem).Id = selectedId Then
                    lstSendPreview.SelectedIndex = i
                    Exit For
                End If
            Next
        End If
        UpdateSendPreviewThumbnail()
    End Sub

    Private Sub LstSendPreview_SelectedIndexChanged(sender As Object, e As EventArgs)
        UpdateSendPreviewThumbnail()
    End Sub

    ''' <summary>選択中画像のサムネイル。ファイルをロックしない読み方で読み込む。</summary>
    Private Sub UpdateSendPreviewThumbnail()
        If picSendPreview Is Nothing Then Return
        Dim oldImage = picSendPreview.Image
        picSendPreview.Image = Nothing
        If oldImage IsNot Nothing Then oldImage.Dispose()
        Dim item = TryCast(If(lstSendPreview Is Nothing, Nothing, lstSendPreview.SelectedItem), SendPreviewItem)
        If item Is Nothing OrElse String.IsNullOrEmpty(item.ImagePath) OrElse Not File.Exists(item.ImagePath) Then Return
        Try
            Dim bytes = File.ReadAllBytes(item.ImagePath)
            Using ms As New MemoryStream(bytes)
                Using loaded = Image.FromStream(ms)
                    picSendPreview.Image = New Bitmap(loaded)
                End Using
            End Using
        Catch
            picSendPreview.Image = Nothing
        End Try
    End Sub

    Private Function SelectedPreviewItem() As SendPreviewItem
        If lstSendPreview Is Nothing Then Return Nothing
        Return TryCast(lstSendPreview.SelectedItem, SendPreviewItem)
    End Function

    Private Async Sub BtnPreviewSend_Click(sender As Object, e As EventArgs)
        Dim item = SelectedPreviewItem()
        If item Is Nothing Then Return
        If Not sendPreviewQueue.Approve(item.Id) Then
            RefreshSendPreviewUI()
            Return
        End If
        sendPreviewQueue.RemoveRange(New List(Of SendPreviewItem) From {item})
        RefreshSendPreviewUI()
        Dim instanceType As VrChatInstanceType = VrChatInstanceType.Unknown
        Dim parsed As VrChatInstanceType
        If Not String.IsNullOrEmpty(item.InstanceTypeName) AndAlso
           [Enum].TryParse(item.InstanceTypeName, True, parsed) Then
            instanceType = parsed
        End If
        Dim storedContext As New RoutingContext With {
            .WorldName = item.WorldName,
            .LocationString = item.LocationString,
            .InstanceType = instanceType}
        Await SendImageNowAsync(item.ImagePath, storedContext)
    End Sub

    Private Sub BtnPreviewHold_Click(sender As Object, e As EventArgs)
        Dim item = SelectedPreviewItem()
        If item Is Nothing Then Return
        sendPreviewQueue.Hold(item.Id)
        RefreshSendPreviewUI()
    End Sub

    Private Sub BtnPreviewExclude_Click(sender As Object, e As EventArgs)
        Dim item = SelectedPreviewItem()
        If item Is Nothing Then Return
        sendPreviewQueue.Exclude(item.Id)
        RefreshSendPreviewUI()
    End Sub

    Private Sub BtnPreviewRelease_Click(sender As Object, e As EventArgs)
        Dim item = SelectedPreviewItem()
        If item Is Nothing Then Return
        sendPreviewQueue.Release(item.Id)
        RefreshSendPreviewUI()
    End Sub

    ' ------------------------------------------------------------------
    ' 振り分けルール UI (hub467)
    ' ------------------------------------------------------------------
    Private Sub RefreshRoutingUI()
        If lstRoutingRules Is Nothing Then Return
        lstRoutingRules.Items.Clear()
        For Each rule In routingStore.Snapshot()
            lstRoutingRules.Items.Add(rule.ToString())
        Next
        If cmbRouteDestination IsNot Nothing Then
            Dim current As String = cmbRouteDestination.Text
            cmbRouteDestination.Items.Clear()
            For Each row As DataGridViewRow In DataGridView1.Rows
                If Not row.IsNewRow Then
                    Dim name As String = Convert.ToString(row.Cells("servername").Value)
                    If Not String.IsNullOrWhiteSpace(name) Then cmbRouteDestination.Items.Add(name)
                End If
            Next
            cmbRouteDestination.Text = current
        End If
    End Sub

    Private Sub BtnRouteAdd_Click(sender As Object, e As EventArgs)
        Dim destination As String = cmbRouteDestination.Text.Trim()
        If String.IsNullOrEmpty(destination) Then Return
        Dim instance As String = If(cmbRouteInstance.SelectedItem, "*").ToString()
        Dim rule As New RoutingRule With {
            .DestinationName = destination,
            .WorldNamePattern = txtRouteWorld.Text.Trim(),
            .InstanceType = If(instance = "*", String.Empty, instance)}
        routingStore.Add(rule)
        RefreshRoutingUI()
    End Sub

    Private Sub BtnRouteDelete_Click(sender As Object, e As EventArgs)
        Dim snapshot = routingStore.Snapshot()
        Dim index As Integer = lstRoutingRules.SelectedIndex
        If index >= 0 AndAlso index < snapshot.Count Then
            routingStore.Remove(snapshot(index))
            RefreshRoutingUI()
        End If
    End Sub

    ''' <summary>
    ''' 送信し、失敗したら永続リトライキューへ入れる。
    ''' 成功したら同じ写真×同じ送信先の残留キュー項目を取り除く
    ''' (残すと後日の再送で二重投稿になる)。
    ''' </summary>
    Friend Async Function SendWithQueueAsync(context As SendContext) As Task(Of SendResult)
        ' hub343: 送信済み台帳に同じ内容のファイルがあれば、二重投稿を避けて送らない
        If IsDuplicateAlreadySent(context) Then
            Return New SendResult With {.Success = True, .Kind = SendFailureKind.None,
                                        .Message = "SkippedDuplicateAlreadySent"}
        End If
        Dim result As SendResult = Await SendToDiscordCoreAsync(context)
        If result.Success Then
            NotifyExternalSendSuccess(context)
        Else
            For Each imagePath In context.ImagePaths
                EnqueueFailure(imagePath, context.WorldName,
                    New SendDestination With {.ServerName = context.ServerName,
                                              .WebhookUrl = context.WebhookUrl}, result,
                    context.InstanceTypeName)
            Next
        End If
        Return result
    End Function

    ''' <summary>
    ''' キュー外の送信成功をリトライキューへ通知し、残留項目を除去する。
    ''' Pro版の連写送信など、共通キューを通らない送信経路からも呼ぶ。
    ''' </summary>
    Friend Sub NotifyExternalSendSuccess(context As SendContext)
        RecordSentToLedger(context)
        If retryQueue.RemoveSent(context.ImagePaths, context.WebhookUrl) > 0 Then
            InvokeIfRequired(AddressOf RefreshQueueUI)
        End If
    End Sub

    ''' <summary>
    ''' hub343: 送信済み台帳に同じ内容のファイルがあれば True を返し、
    ''' スキップ理由をログへ残す (再起動・監視再開後の二重投稿防止)。
    ''' </summary>
    Private Function IsDuplicateAlreadySent(context As SendContext) As Boolean
        If context Is Nothing OrElse context.ImagePaths Is Nothing OrElse
           context.ImagePaths.Count = 0 Then Return False
        Dim imagePath As String = context.ImagePaths(0)
        If Not sentLedger.IsAlreadySent(imagePath) Then Return False
        InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("DuplicateSendSkippedMessage") &
            ": " & Path.GetFileName(imagePath) & " (" & context.ServerName & ")"))
        Return True
    End Function

    ''' <summary>hub343: 送信成功を台帳へ記録する (同じハッシュは1回だけ)。</summary>
    Private Sub RecordSentToLedger(context As SendContext)
        If context Is Nothing Then Return
        Try
            For Each imagePath In context.ImagePaths
                sentLedger.RecordSent(imagePath, context.ServerName)
            Next
        Catch
            ' 台帳記録の失敗で送信結果を変えない
        End Try
    End Sub

    Private Sub EnqueueFailure(imagePath As String, worldName As String,
                               dest As SendDestination, result As SendResult,
                               Optional instanceTypeName As String = "")
        retryQueue.Enqueue(imagePath, worldName, dest.ServerName, dest.WebhookUrl, result,
                           Nothing, "", instanceTypeName)
        InvokeIfRequired(Sub()
                             ListBox1.Items.Add(GetLocalizedString("RetryQueuedMessage") &
                                 ": " & dest.ServerName & " - " & Path.GetFileName(imagePath))
                             RefreshQueueUI()
                         End Sub)
    End Sub

    ''' <summary>グリッドで ON の送信先 (平文 URL)。</summary>
    Friend Function CollectEnabledDestinations() As List(Of SendDestination)
        Dim result As New List(Of SendDestination)
        For Each row As DataGridViewRow In DataGridView1.Rows
            If Not row.IsNewRow AndAlso row.Cells("onoff").Value IsNot Nothing AndAlso
               CBool(row.Cells("onoff").Value) Then
                Dim url As String = WebhookSecretProtector.Unprotect(
                    Convert.ToString(row.Cells("WebHookURL").Value))
                If Not String.IsNullOrWhiteSpace(url) Then
                    result.Add(New SendDestination With {
                        .ServerName = Convert.ToString(row.Cells("servername").Value),
                        .WebhookUrl = url})
                End If
            End If
        Next
        Return result
    End Function

    ''' <summary>最新の VRChat ログから現在のワールド名を得る。</summary>
    Friend Function ResolveCurrentWorldName() As String
        Dim baseLogFolder As String = PackageStartup.VrChatLogFolderPath()
        If Not Directory.Exists(baseLogFolder) Then
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("LogFolderNotFoundMessage") & ": " & baseLogFolder))
            Return String.Empty
        End If
        Dim logFiles = Directory.GetFiles(baseLogFolder, "output_log_*.txt", SearchOption.AllDirectories)
        If logFiles.Length = 0 Then
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("LogFilesNotFoundMessage")))
            Return String.Empty
        End If
        Dim latestLogFile = logFiles.OrderByDescending(Function(f) New FileInfo(f).LastWriteTime).FirstOrDefault()
        If latestLogFile Is Nothing Then Return String.Empty
        Return ExtractWorldNameFromLog(latestLogFile)
    End Function

    ''' <summary>最新の VRChat ログファイルパス (Pro 版のログ解析用)。</summary>
    Friend Function LatestVrChatLogPath() As String
        Dim baseLogFolder As String = PackageStartup.VrChatLogFolderPath()
        If Not Directory.Exists(baseLogFolder) Then Return String.Empty
        Dim logFiles = Directory.GetFiles(baseLogFolder, "output_log_*.txt", SearchOption.AllDirectories)
        If logFiles.Length = 0 Then Return String.Empty
        Return logFiles.OrderByDescending(Function(f) New FileInfo(f).LastWriteTime).FirstOrDefault()
    End Function

    ' ------------------------------------------------------------------
    ' 定期処理: 遅延送信の期限到来 + リトライキューの自動再送
    ' ------------------------------------------------------------------
    Private Async Sub SendControlTimer_Tick(sender As Object, e As EventArgs)
        Dim due = delayedScheduler.TakeDue(DateTime.UtcNow)
        If due.Count > 0 Then
            RefreshPendingUI()
            For Each pending In due
                ' 予約時に保持した撮影時点の文脈で送る (現在の現在地では選ばない)
                Dim storedContext As New RoutingContext With {
                    .WorldName = pending.WorldName,
                    .LocationString = pending.LocationString,
                    .InstanceType = pending.InstanceType}
                Await SendImageNowAsync(pending.ImagePath, storedContext)
            Next
        ElseIf delayedScheduler.Count > 0 Then
            RefreshPendingUI() ' 残り秒数の表示更新
        End If

        Await ProcessRetryQueueAsync()
    End Sub

    ''' <summary>
    ''' 自動再送 (Retryable のみ)。NeedsConfirmation / Permanent は
    ''' 二重投稿・無駄な再送を避けるため自動では送らない。
    ''' </summary>
    ''' <summary>
    ''' キュー処理の排他ゲート。自動再送・手動再送・キュー消去で共有し、
    ''' await 中に別の経路が同じ項目を送る競合 (二重投稿) を防ぐ。
    ''' </summary>
    Private Function TryBeginQueueProcessing() As Boolean
        If queueProcessing Then Return False
        queueProcessing = True
        If btnManualResend IsNot Nothing Then btnManualResend.Enabled = False
        If btnClearQueue IsNot Nothing Then btnClearQueue.Enabled = False
        Return True
    End Function

    Private Sub EndQueueProcessing()
        queueProcessing = False
        If btnManualResend IsNot Nothing Then btnManualResend.Enabled = True
        If btnClearQueue IsNot Nothing Then btnClearQueue.Enabled = True
        InvokeIfRequired(AddressOf RefreshQueueUI)
    End Sub

    Friend Async Function ProcessRetryQueueAsync() As Task
        Dim dueItems = retryQueue.DueItems(DateTime.UtcNow)
        If dueItems.Count = 0 Then Return
        If Not TryBeginQueueProcessing() Then Return

        Try
            For Each item In dueItems
                Await ResendQueueItemAsync(item)
            Next
        Finally
            EndQueueProcessing()
        End Try
    End Function

    ''' <summary>
    ''' キュー項目を1件再送する。送信前にクレームを永続化し、
    ''' クレームできない項目 (他経路が送信中) は送らない。
    ''' </summary>
    Private Async Function ResendQueueItemAsync(item As RetryQueueItem) As Task
        If Not File.Exists(item.ImagePath) Then
            retryQueue.Remove(item)
            Return
        End If
        If item.RoutingPending Then
            Await ResendRoutingPendingItemAsync(item)
            Return
        End If
        If String.IsNullOrEmpty(item.WebhookUrl) Then
            ' Webhook URL を復号できない等。空URLへ送らず項目を残す
            ' (暗号文は保持されているので、元の環境で開けば復旧できる)。
            Return
        End If
        Dim worldName As String = item.WorldName
        Dim instanceType As VrChatInstanceType = VrChatInstanceType.Unknown
        Dim storedType As VrChatInstanceType
        If Not String.IsNullOrEmpty(item.InstanceTypeName) AndAlso
           [Enum].TryParse(item.InstanceTypeName, True, storedType) Then
            instanceType = storedType
        End If
        If String.IsNullOrEmpty(worldName) Then
            ' 旧形式項目 (ワールド名なしで全送信先へ入ったもの) は、ルーティングが
            ' 未評価のまま送らない。再送時に解決できた場合のみルールを評価し、
            ' この送信先が選ばれなければ送らずに項目を閉じる。解決できない
            ' 場合は送信せず項目を残し、手動確認に委ねる (安全側)。
            Dim resolved As RoutingContext = ResolveCurrentRoutingContext()
            If String.IsNullOrEmpty(resolved.WorldName) Then Return
            worldName = resolved.WorldName
            instanceType = resolved.InstanceType
            Dim selfDest As New SendDestination With {
                .ServerName = item.ServerName, .WebhookUrl = item.WebhookUrl}
            Dim selected As List(Of SendDestination) = Nothing
            WebhookRouter.TrySelectRoutingPendingDestinations(
                New List(Of SendDestination) From {selfDest}, routingStore.Snapshot(),
                worldName, instanceType, selected)
            If selected Is Nothing OrElse selected.Count = 0 Then
                retryQueue.Remove(item)
                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("NoRouteMatchedMessage") &
                    ": " & worldName & " [" & instanceType.ToString() & "]"))
                Return
            End If
        End If

        If Not retryQueue.TryClaim(item) Then Return

        Dim context As New SendContext With {
            .WebhookUrl = item.WebhookUrl,
            .ServerName = item.ServerName,
            .WorldName = worldName,
            .InstanceTypeName = If(instanceType = VrChatInstanceType.Unknown,
                                   item.InstanceTypeName, instanceType.ToString()),
            .CaptureTime = File.GetCreationTime(item.ImagePath)}
        context.ImagePaths.Add(item.ImagePath)

        ' hub343: 再送でも台帳を確認し、送信済みなら送らずに項目を閉じる
        If IsDuplicateAlreadySent(context) Then
            retryQueue.MarkSuccess(item)
            Return
        End If
        Dim result As SendResult = Await SendToDiscordCoreAsync(context)
        If result.Success Then
            RecordSentToLedger(context)
            retryQueue.MarkSuccess(item)
        Else
            retryQueue.MarkFailure(item, result)
        End If
    End Function

    ''' <summary>
    ''' ルーティング保留項目の再送。再送時点でワールド名を解決できた場合のみ
    ''' ルール評価で送信先を決めて送る。解決できない場合は送信せず保留の
    ''' まま残す (ルーティング未評価のまま全送信先へは送らない = 安全側)。
    ''' 送信に失敗した送信先は、ワールド名確定済みの通常項目として
    ''' 改めてキューへ入る (従来の再送分類は変更しない)。
    ''' </summary>
    Private Async Function ResendRoutingPendingItemAsync(item As RetryQueueItem) As Task
        Dim resolved As RoutingContext = ResolveCurrentRoutingContext()
        Dim selected As List(Of SendDestination) = Nothing
        If Not WebhookRouter.TrySelectRoutingPendingDestinations(
                CollectEnabledDestinations(), routingStore.Snapshot(),
                resolved.WorldName, resolved.InstanceType, selected) Then
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("RetryQueuedMessage") &
                ": [RoutingPending] " & Path.GetFileName(item.ImagePath)))
            Return
        End If
        If Not retryQueue.TryClaim(item) Then Return
        If selected.Count = 0 Then
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("NoRouteMatchedMessage") &
                ": " & resolved.WorldName & " [" & resolved.InstanceType.ToString() & "]"))
            retryQueue.MarkSuccess(item)
            Return
        End If
        For Each dest In selected
            Dim context As New SendContext With {
                .WebhookUrl = dest.WebhookUrl,
                .ServerName = dest.ServerName,
                .WorldName = resolved.WorldName,
                .InstanceTypeName = resolved.InstanceType.ToString(),
                .CaptureTime = File.GetCreationTime(item.ImagePath)}
            context.ImagePaths.Add(item.ImagePath)
            Dim result As SendResult = Await SendToDiscordCoreAsync(context)
            If result.Success Then
                NotifyExternalSendSuccess(context)
            Else
                EnqueueFailure(item.ImagePath, resolved.WorldName, dest, result,
                               resolved.InstanceType.ToString())
            End If
        Next
        ' 保留項目自体は閉じる (失敗分は通常項目としてキューへ移行済み)
        retryQueue.MarkSuccess(item)
    End Function

    ' ------------------------------------------------------------------
    ' UI イベント: 遅延キャンセル / 手動再送 / キュー消去
    ' ------------------------------------------------------------------
    Private Sub BtnCancelPending_Click(sender As Object, e As EventArgs)
        Dim snapshot = delayedScheduler.Snapshot()
        Dim index As Integer = lstPendingSends.SelectedIndex
        If index >= 0 AndAlso index < snapshot.Count Then
            If delayedScheduler.Cancel(snapshot(index).Id) Then
                ListBox1.Items.Add(GetLocalizedString("DelayedSendCancelledMessage") &
                    ": " & Path.GetFileName(snapshot(index).ImagePath))
            End If
        Else
            Dim cancelled As Integer = delayedScheduler.CancelAll()
            If cancelled > 0 Then
                ListBox1.Items.Add(GetLocalizedString("DelayedSendCancelledMessage") & ": " & cancelled)
            End If
        End If
        RefreshPendingUI()
    End Sub

    Private Async Sub BtnManualResend_Click(sender As Object, e As EventArgs)
        If retryQueue.Count = 0 Then Return
        ' 投稿済みの可能性がある項目を含むため、確認してから送る (二重投稿対策)
        Dim answer = MessageBox.Show(GetLocalizedString("ManualResendConfirmMessage"),
                                     GetLocalizedString("RetryQueueTitle"),
                                     MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
        If answer <> DialogResult.Yes Then Return
        ' 自動再送と競合しないよう、同じゲートを通す (二重投稿防止)
        If Not TryBeginQueueProcessing() Then Return
        Try
            For Each item In retryQueue.Snapshot()
                Await ResendQueueItemAsync(item)
            Next
        Finally
            EndQueueProcessing()
        End Try
    End Sub

    Private Sub BtnClearQueue_Click(sender As Object, e As EventArgs)
        If queueProcessing Then Return
        If retryQueue.Count = 0 Then Return
        Dim answer = MessageBox.Show(GetLocalizedString("ClearQueueConfirmMessage"),
                                     GetLocalizedString("RetryQueueTitle"),
                                     MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
        If answer <> DialogResult.Yes Then Return
        retryQueue.Clear()
        RefreshQueueUI()
    End Sub

    Private Sub RefreshPendingUI()
        If lstPendingSends Is Nothing Then Return
        lstPendingSends.Items.Clear()
        Dim now As DateTime = DateTime.UtcNow
        For Each pending In delayedScheduler.Snapshot()
            lstPendingSends.Items.Add(Path.GetFileName(pending.ImagePath) &
                " (" & pending.RemainingSeconds(now) & "s)")
        Next
    End Sub

    Private Sub RefreshQueueUI()
        If lstRetryQueue Is Nothing OrElse lblQueueCount Is Nothing Then Return
        lblQueueCount.Text = GetLocalizedString("QueueCountLabel").Replace("{0}", retryQueue.Count.ToString())
        lstRetryQueue.Items.Clear()
        For Each item In retryQueue.Snapshot()
            lstRetryQueue.Items.Add(item.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") &
                "  " & item.ServerName & "  " & Path.GetFileName(item.ImagePath) &
                "  [" & item.Kind.ToString() & "]" &
                If(item.RoutingPending, " [RoutingPending]", ""))
        Next
    End Sub

    ' ------------------------------------------------------------------
    ' プロファイル (decision30)
    ' ------------------------------------------------------------------
    Private Sub RefreshProfileCombo()
        If cmbProfile Is Nothing Then Return
        Dim activeName As String = config.AppSettings.Settings("ActiveProfile")?.Value
        cmbProfile.Items.Clear()
        For Each profile In profileStore.Snapshot()
            cmbProfile.Items.Add(profile.Name)
        Next
        If Not String.IsNullOrEmpty(activeName) AndAlso cmbProfile.Items.Contains(activeName) Then
            cmbProfile.SelectedItem = activeName
        ElseIf cmbProfile.Items.Count > 0 Then
            cmbProfile.SelectedIndex = 0
        End If
    End Sub

    Private Function CaptureGridAsProfile(name As String) As SendProfile
        Dim profile As New SendProfile With {.Name = name}
        For Each row As DataGridViewRow In DataGridView1.Rows
            If Not row.IsNewRow Then
                Dim profileRow As New SendProfileRow With {
                    .OnOff = row.Cells("onoff").Value IsNot Nothing AndAlso CBool(row.Cells("onoff").Value),
                    .ServerName = Convert.ToString(row.Cells("servername").Value)}
                Dim cellValue As String = Convert.ToString(row.Cells("WebHookURL").Value)
                If WebhookSecretProtector.IsUndecryptable(cellValue) Then
                    ' 復号できない暗号文は空へ潰さずそのまま保持する
                    profileRow.WebhookUrlProtected = cellValue
                Else
                    profileRow.WebhookUrl = WebhookSecretProtector.Unprotect(cellValue)
                End If
                profile.Rows.Add(profileRow)
            End If
        Next
        Return profile
    End Function

    Private Sub BtnProfileApply_Click(sender As Object, e As EventArgs)
        If cmbProfile.SelectedItem Is Nothing Then Return
        Dim profile = profileStore.Find(cmbProfile.SelectedItem.ToString())
        If profile Is Nothing Then Return

        Dim dataTable As New DataTable()
        dataTable.Columns.Add("onoff", GetType(Boolean))
        dataTable.Columns.Add("servername", GetType(String))
        dataTable.Columns.Add("WebHookURL", GetType(String))
        For Each profileRow In profile.Rows
            Dim dataRow = dataTable.NewRow()
            dataRow("onoff") = profileRow.OnOff
            dataRow("servername") = profileRow.ServerName
            ' 復号できない暗号文はグリッドにも暗号文のまま入れ、保存で消さない
            dataRow("WebHookURL") = If(
                WebhookSecretProtector.IsUndecryptable(profileRow.WebhookUrlProtected),
                profileRow.WebhookUrlProtected, profileRow.WebhookUrl)
            dataTable.Rows.Add(dataRow)
        Next
        DataGridView1.DataSource = dataTable
        UpdateDataGridViewLanguage()
        SaveDataGridView()
        SaveSettings("ActiveProfile", profile.Name)
        ListBox1.Items.Add(GetLocalizedString("ProfileAppliedMessage") & ": " & profile.Name)
    End Sub

    Private Sub BtnProfileSave_Click(sender As Object, e As EventArgs)
        Dim name As String = txtProfileName.Text.Trim()
        If String.IsNullOrEmpty(name) AndAlso cmbProfile.SelectedItem IsNot Nothing Then
            name = cmbProfile.SelectedItem.ToString()
        End If
        If String.IsNullOrEmpty(name) Then Return
        profileStore.Upsert(CaptureGridAsProfile(name))
        RefreshProfileCombo()
        cmbProfile.SelectedItem = name
        ListBox1.Items.Add(GetLocalizedString("ProfileSavedMessage") & ": " & name)
    End Sub

    Private Sub BtnProfileDelete_Click(sender As Object, e As EventArgs)
        If cmbProfile.SelectedItem Is Nothing Then Return
        Dim name As String = cmbProfile.SelectedItem.ToString()
        If profileStore.Delete(name) Then
            RefreshProfileCombo()
            ListBox1.Items.Add(GetLocalizedString("ProfileDeletedMessage") & ": " & name)
        End If
    End Sub

End Class
