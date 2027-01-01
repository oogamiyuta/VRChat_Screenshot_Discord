Imports System.ComponentModel
Imports System.Configuration
Imports System.IO
Imports System.Net.Http
Imports System.Reflection
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json

Public Class Form1
    Private watcher As FileSystemWatcher
    Private httpClient As HttpClient = DiscordHttpClientFactory.CreateClient()
    Private currentLanguage As String = "ja" ' 言語の初期設定
    Private ReadOnly processingFiles As New System.Collections.Concurrent.ConcurrentDictionary(Of String, Boolean)
    Private appDataPath As String = PackageStartup.SettingsFolderPath()
    Private configFilePath As String = Path.Combine(appDataPath, "VRChat_Screenshot_Discord.dll.config")
    Private configMap As New ExeConfigurationFileMap() With {.ExeConfigFilename = configFilePath}
    Private config As Configuration = ConfigurationManager.OpenMappedExeConfiguration(configMap, ConfigurationUserLevel.None)
    Private isInitializing As Boolean = True
    Private isAdjustingLayout As Boolean = False
    Private hasUserResizedWidth As Boolean = False
    Private baseFormWidth As Integer = 0
    Private latestGitHubVersion As String = String.Empty

    ' Pro版フック (共通コード側は受け口だけ用意し、実体はPro版が差し込む)。
    ' ProSendHook: 送信直前に文脈を調整する (フォーラム投稿先・追加Embed等)。
    ' ProAfterSend: 送信結果を受け取る (アーカイブ・スレッドID記録等)。
    <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Friend Property ProSendHook As Func(Of SendContext, SendContext)
    <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Friend Property ProAfterSend As Action(Of SendContext, SendResult)

    Private Sub Form1_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        isInitializing = True
        Try
            baseFormWidth = Me.Width

            ' AppDataフォルダの作成
            If Not Directory.Exists(appDataPath) Then
                Directory.CreateDirectory(appDataPath)
            End If

            ' 言語設定を読み込み
            currentLanguage = LoadLanguageSelection()
            If String.IsNullOrEmpty(currentLanguage) Then
                currentLanguage = "ja" ' デフォルト値
            End If

            ' 設定値の読み込み
            TextBox1.Text = config.AppSettings.Settings("FolderPath")?.Value
            Dim compressionSetting As String = config.AppSettings.Settings("Compression")?.Value
            If String.IsNullOrEmpty(compressionSetting) Then
                Compression.Checked = True ' デフォルトでON
            Else
                Compression.Checked = Convert.ToBoolean(compressionSetting)
            End If

            ' リンクボタンの初期化
            InitializeUpdateLinkButton()

            ' 言語リストをComboBoxに追加
            LoadLanguages()

            ' DataGridViewの内容をロード
            LoadDataGridView()

            ' 送信コントロール (プロファイル/遅延送信/リトライキュー/マスク表示)
            InitializeSendControl()

            ' MSIX パッケージ時のみ: StartupTask チェックボックス追加
            InitializePackageStartup()

            ' UIを初期化（テキストおよび動的レイアウト最適化）
            UpdateUIForLanguage()
        Finally
            isInitializing = False
        End Try

        ' GitHubのバージョンチェック
        ' (MSIX/Store 版は Store 経由で更新されるため、外部ダウンロード誘導はしない)
        If Not PackageStartup.IsPackaged Then
            CheckGitHubVersion()
        End If
    End Sub

    Private Sub LoadLanguages()
        ComboBoxLanguage.Items.Clear()

        ' 言語をインデックス順に追加
        ComboBoxLanguage.Items.Add(GetLocalizedString("Language_Japanese")) ' インデックス 0
        ComboBoxLanguage.Items.Add(GetLocalizedString("Language_English")) ' インデックス 1
        ComboBoxLanguage.Items.Add(GetLocalizedString("Language_Korean"))  ' インデックス 2
        ComboBoxLanguage.Items.Add(GetLocalizedString("Language_Chinese")) ' インデックス 3

        ' 現在の言語に対応するインデックスを選択
        Select Case currentLanguage
            Case "ja"
                ComboBoxLanguage.SelectedIndex = 0
            Case "en"
                ComboBoxLanguage.SelectedIndex = 1
            Case "ko"
                ComboBoxLanguage.SelectedIndex = 2
            Case "zh"
                ComboBoxLanguage.SelectedIndex = 3
            Case Else
                ComboBoxLanguage.SelectedIndex = 0 ' デフォルトは日本語
        End Select
    End Sub

    Private Sub InitializeUpdateLinkButton()
        With UpdateLinkButton
            .Text = GetLocalizedString("UpdateDownloadButtonText")
            .Visible = False
        End With
        AddHandler UpdateLinkButton.Click, AddressOf OpenUpdateLink
    End Sub

    Private Sub Button1_Click(sender As Object, e As EventArgs) Handles Button1.Click
        StartWatching()
    End Sub

    ''' <summary>監視中かどうか (Pro版のVRChat起動検知からも参照する)。</summary>
    Friend ReadOnly Property IsWatching As Boolean
        Get
            Return watcher IsNot Nothing AndAlso watcher.EnableRaisingEvents
        End Get
    End Property

    ''' <summary>
    ''' フォルダ監視を開始する。設定が不足している場合は理由を表示して False。
    ''' Pro版のVRChat起動検知 (decision27) からも呼ばれる。
    ''' </summary>
    Friend Function StartWatching() As Boolean
        Dim folderPath As String = TextBox1.Text
        Dim destinations = CollectEnabledDestinations()

        If String.IsNullOrWhiteSpace(folderPath) OrElse destinations.Count = 0 Then
            MessageBox.Show(GetLocalizedString("FolderPathInputMessage"))
            Return False
        End If

        If Not Directory.Exists(folderPath) Then
            MessageBox.Show(GetLocalizedString("FolderNotExistMessage"))
            Return False
        End If

        SaveSettings("FolderPath", folderPath)
        ' WebhookUrl の保存は DataGridView1 の内容に基づいて行う必要があります
        SaveDataGridView()

        If watcher IsNot Nothing Then
            watcher.Dispose()
        End If
        watcher = New FileSystemWatcher()
        watcher.Path = folderPath
        watcher.Filter = "*.png"
        watcher.IncludeSubdirectories = True
        watcher.NotifyFilter = NotifyFilters.FileName Or NotifyFilters.CreationTime
        AddHandler watcher.Created, AddressOf OnNewImageCreated
        watcher.EnableRaisingEvents = True

        InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("StartWatchingMessage") & ": " & folderPath))
        Return True
    End Function

    ''' <summary>フォルダ監視を停止する (Pro版のVRChat終了検知からも呼ばれる)。</summary>
    Friend Sub StopWatching()
        If watcher IsNot Nothing Then
            watcher.EnableRaisingEvents = False
            watcher.Dispose()
            watcher = Nothing
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("WatchingStoppedMessage")))
        End If
    End Sub

    Private Async Sub CheckGitHubVersion()
        Try
            Dim currentVersion As String = NormalizeVersion(GetCurrentVersion())
            Dim latestVersion As String = Await GetLatestGitHubVersionAsync()

            latestVersion = latestVersion.Replace("Ver.", "").Trim()
            latestGitHubVersion = latestVersion

            If Not String.IsNullOrEmpty(latestVersion) AndAlso currentVersion <> latestVersion Then
                UpdateFormTitle()
                UpdateLinkButton.Visible = True
                OptimizeLayoutForCurrentLanguage()

                Dim message As String = String.Format(
                    GetLocalizedString("UpdateAvailableMessage").Replace("{currentVersion}", currentVersion).Replace("{latestVersion}", latestVersion) &
                    Environment.NewLine & GetLocalizedString("UpdateDownloadMessage").Replace("{latestVersion}", latestVersion),
                    currentVersion, latestVersion)

                Dim result As DialogResult = MessageBox.Show(message,
                    GetLocalizedString("UpdateCheckTitle"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Exclamation,
                    MessageBoxDefaultButton.Button1)

                If result = DialogResult.Yes Then
                    OpenUpdateLink(Nothing, Nothing)
                End If
            Else
                UpdateFormTitle()
                UpdateLinkButton.Visible = False
                OptimizeLayoutForCurrentLanguage()
            End If
        Catch ex As Exception
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("GitHubVersionCheckError") & ": " & ex.Message))
        End Try
    End Sub

    Private Function GetLocalizedString(key As String) As String
        Dim localizedString As String = Nothing

        Select Case currentLanguage
            Case "ja"
                localizedString = My.Resources.Resources.ResourceManager.GetString(key, New System.Globalization.CultureInfo("ja"))
            Case "en"
                localizedString = My.Resources.Resources.ResourceManager.GetString(key, New System.Globalization.CultureInfo("en"))
            Case "ko"
                localizedString = My.Resources.Resources.ResourceManager.GetString(key, New System.Globalization.CultureInfo("ko"))
            Case "zh"
                localizedString = My.Resources.Resources.ResourceManager.GetString(key, New System.Globalization.CultureInfo("zh"))
            Case Else
                localizedString = My.Resources.Resources.ResourceManager.GetString(key, New System.Globalization.CultureInfo("ja"))
        End Select

        If String.IsNullOrEmpty(localizedString) Then
            localizedString = "リソースが見つかりませんでした: " & key
        End If

        Return localizedString
    End Function

    Private Sub OpenUpdateLink(sender As Object, e As EventArgs)
        Process.Start("https://yuta-vtuber.booth.pm/items/6396052")
    End Sub

    Private Sub SaveSettings(key As String, value As String)
        If Not Directory.Exists(appDataPath) Then
            Directory.CreateDirectory(appDataPath)
        End If

        If config.AppSettings.Settings(key) Is Nothing Then
            config.AppSettings.Settings.Add(key, value)
        Else
            config.AppSettings.Settings(key).Value = value
        End If
        config.Save(ConfigurationSaveMode.Modified)
        ConfigurationManager.RefreshSection("appSettings")
    End Sub

    Private Function GetCurrentVersion() As String
        Return Assembly.GetExecutingAssembly().GetName().Version.ToString()
    End Function

    Private Async Function GetLatestGitHubVersionAsync() As Task(Of String)
        Dim url As String = "https://api.github.com/repos/oogamiyuta/VRChat_Screenshot_Discord/releases/latest"
        If httpClient.DefaultRequestHeaders.UserAgent.Count = 0 Then
            httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("MyApp")
        End If
        Dim response = Await httpClient.GetStringAsync(url)
        Dim jsonResponse = JsonConvert.DeserializeObject(Of Dictionary(Of String, Object))(response)

        Return jsonResponse("tag_name").ToString()
    End Function

    Private Function NormalizeVersion(version As String) As String
        Dim match = Regex.Match(version, "(\d+\.\d+\.\d+\.\d+)")
        Return If(match.Success, match.Groups(1).Value, "")
    End Function

    Private Async Sub OnNewImageCreated(sender As Object, e As FileSystemEventArgs)
        ' 同じファイルへの Created イベントの重複発火による二重送信を防ぐ
        If Not processingFiles.TryAdd(e.FullPath, True) Then
            Return
        End If

        Try
            ' 書き込み中ファイルを送らないよう、PNG の書き込み完了を待ってから処理する
            ' (サイズ安定 + IEND 終端確認: FileReadyWaiter)
            If Not Await FileReadyWaiter.WaitForFileReadyAsync(e.FullPath) Then
                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("FileNotReadyMessage") & ": " & e.FullPath))
                Return
            End If

            ' 遅延送信 (キャンセル猶予) とリトライキューを通して送信する
            Await DispatchImageAsync(e.FullPath)
        Catch ex As Exception
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("ErrorOccurredMessage") & ": " & ex.Message))
        Finally
            Dim removedValue As Boolean
            processingFiles.TryRemove(e.FullPath, removedValue)
        End Try
    End Sub

    Private Sub InvokeIfRequired(action As Action)
        If InvokeRequired Then
            Invoke(action)
        Else
            action()
        End If
    End Sub

    Private Sub SaveLanguageSelection(language As String)
        SaveSettings("Language", language)
    End Sub

    Private Function LoadLanguageSelection() As String
        Return config.AppSettings.Settings("Language")?.Value
    End Function

    Private Async Sub ComboBoxLanguage_SelectedIndexChanged(sender As Object, e As EventArgs) Handles ComboBoxLanguage.SelectedIndexChanged
        If isInitializing Then
            Return
        End If

        ' インデックスで言語を判定
        Select Case ComboBoxLanguage.SelectedIndex
            Case 0 : currentLanguage = "ja"
            Case 1 : currentLanguage = "en"
            Case 2 : currentLanguage = "ko"
            Case 3 : currentLanguage = "zh"
            Case Else : currentLanguage = "ja" ' デフォルト
        End Select

        SaveLanguageSelection(currentLanguage)
        UpdateUIForLanguage()

        ' 最新バージョン情報が未取得の場合のみ非同期で再取得を試みる
        If String.IsNullOrEmpty(latestGitHubVersion) Then
            Try
                Dim latestVersion As String = Await GetLatestGitHubVersionAsync()
                latestGitHubVersion = latestVersion.Replace("Ver.", "").Trim()
                Dim currentVersion As String = NormalizeVersion(GetCurrentVersion())
                UpdateLinkButton.Visible = Not String.IsNullOrEmpty(latestGitHubVersion) AndAlso currentVersion <> latestGitHubVersion
                UpdateFormTitle()
                OptimizeLayoutForCurrentLanguage()
            Catch
                ' オフライン時などは現在の表示を維持
            End Try
        End If
    End Sub

    Private Sub UpdateUIForLanguage()
        SuspendFormLayouts()
        Try
            Label1.Text = GetLocalizedString("Language")
            Label2.Text = GetLocalizedString("Label2")
            Button1.Text = GetLocalizedString("start")
            UpdateLinkButton.Text = GetLocalizedString("UpdateDownloadButtonText")
            Compression.Text = GetLocalizedString("10MBCompression")
            TabControl1.TabPages(0).Text = GetLocalizedString("Page1")
            TabControl1.TabPages(1).Text = GetLocalizedString("Page2")
            RefreshSendControlTexts()
            RefreshPackageStartupText()
            UpdateDataGridViewLanguage()
            UpdateFormTitle()
        Finally
            ResumeFormLayouts()
        End Try

        OptimizeLayoutForCurrentLanguage()
    End Sub

    Private Sub UpdateFormTitle()
        Dim currentVersion As String = NormalizeVersion(GetCurrentVersion())
        If Not String.IsNullOrEmpty(latestGitHubVersion) AndAlso currentVersion <> latestGitHubVersion Then
            Me.Text = GetLocalizedString("AppTitleWithUpdate").Replace("{currentVersion}", currentVersion).Replace("{latestVersion}", latestGitHubVersion)
        Else
            Me.Text = GetLocalizedString("AppTitle").Replace("{currentVersion}", currentVersion)
        End If
    End Sub

    Private Sub UpdateDataGridViewLanguage()
        If DataGridView1.Columns.Count = 0 Then
            Return
        End If

        DataGridView1.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False

        If DataGridView1.Columns.Contains("onoff") Then
            DataGridView1.Columns("onoff").HeaderText = GetLocalizedString("onoff")
            DataGridView1.Columns("onoff").AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells
        End If
        If DataGridView1.Columns.Contains("servername") Then
            DataGridView1.Columns("servername").HeaderText = GetLocalizedString("servername")
            DataGridView1.Columns("servername").AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells
        End If
        If DataGridView1.Columns.Contains("WebHookURL") Then
            DataGridView1.Columns("WebHookURL").AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
        End If

        If DataGridView1.IsHandleCreated Then
            DataGridView1.AutoResizeColumnHeadersHeight()
        End If
        DataGridView1.PerformLayout()
    End Sub

    Private Sub UpdateLanguageComboBoxWidth()
        Dim maxItemWidth As Integer = 0
        For Each item As Object In ComboBoxLanguage.Items
            Dim itemText As String = If(item?.ToString(), String.Empty)
            Dim measured As Size = TextRenderer.MeasureText(itemText, ComboBoxLanguage.Font)
            If measured.Width > maxItemWidth Then
                maxItemWidth = measured.Width
            End If
        Next

        Dim extraWidth As Integer = SystemInformation.VerticalScrollBarWidth + LogicalToDeviceUnits(20)
        Dim optimalWidth As Integer = Math.Max(LogicalToDeviceUnits(90), maxItemWidth + extraWidth)
        ComboBoxLanguage.Width = optimalWidth
        ComboBoxLanguage.DropDownWidth = optimalWidth
    End Sub

    Private Sub OptimizeLayoutForCurrentLanguage()
        If IsDisposed Then
            Return
        End If

        SuspendFormLayouts()
        Try
            ' コンボボックス幅を全言語項目に合わせて最適化
            UpdateLanguageComboBoxWidth()

            ' ボタンの余白・最小サイズを現在のフォントとDPIに合わせて最適化
            Dim controlHeight As Integer = Math.Max(Math.Max(TextBox1.Height, ComboBoxLanguage.Height), LogicalToDeviceUnits(24))
            Button1.Padding = New Padding(LogicalToDeviceUnits(10), 0, LogicalToDeviceUnits(10), 0)
            Dim baseButton1MinWidth As Integer = LogicalToDeviceUnits(96)
            Button1.MinimumSize = New Size(baseButton1MinWidth, controlHeight)

            UpdateLinkButton.Padding = New Padding(LogicalToDeviceUnits(8), 0, LogicalToDeviceUnits(8), 0)
            Dim baseUpdateBtnMinWidth As Integer = LogicalToDeviceUnits(90)
            UpdateLinkButton.MinimumSize = New Size(baseUpdateBtnMinWidth, controlHeight)

            ' 更新ボタン表示時は上下の右端ボタン幅を揃え、左右のラインを綺麗に揃える
            If UpdateLinkButton.Visible Then
                Dim unifiedButtonWidth As Integer = Math.Max(
                    Button1.GetPreferredSize(Size.Empty).Width,
                    UpdateLinkButton.GetPreferredSize(Size.Empty).Width)
                Button1.MinimumSize = New Size(unifiedButtonWidth, controlHeight)
                UpdateLinkButton.MinimumSize = New Size(unifiedButtonWidth, controlHeight)
            End If
        Finally
            ResumeFormLayouts()
        End Try

        ' 各行・タブで文字切れや重なりが起きない必要最小幅を算出
        Dim compressionPref As Size = Compression.GetPreferredSize(Size.Empty)
        Dim label1Pref As Size = Label1.GetPreferredSize(Size.Empty)
        Dim updateBtnPref As Size = If(UpdateLinkButton.Visible, UpdateLinkButton.GetPreferredSize(Size.Empty), Size.Empty)
        Dim headerMinGap As Integer = LogicalToDeviceUnits(12)

        Dim requiredHeaderWidth As Integer =
            compressionPref.Width + Compression.Margin.Horizontal +
            headerMinGap +
            label1Pref.Width + Label1.Margin.Horizontal +
            ComboBoxLanguage.Width + ComboBoxLanguage.Margin.Horizontal +
            If(UpdateLinkButton.Visible, updateBtnPref.Width + UpdateLinkButton.Margin.Horizontal, 0)

        Dim label2Pref As Size = Label2.GetPreferredSize(Size.Empty)
        Dim requiredLabel2Width As Integer = label2Pref.Width + Label2.Margin.Horizontal

        Dim button1Pref As Size = Button1.GetPreferredSize(Size.Empty)
        Dim minTextBoxWidth As Integer = LogicalToDeviceUnits(260)
        Dim requiredPathWidth As Integer = minTextBoxWidth + TextBox1.Margin.Horizontal + button1Pref.Width + Button1.Margin.Horizontal

        Dim requiredGridWidth As Integer = 0
        If DataGridView1.Columns.Count >= 3 Then
            Dim headerFont As Font = If(DataGridView1.ColumnHeadersDefaultCellStyle.Font, DataGridView1.Font)
            Dim onoffHeaderWidth As Integer = TextRenderer.MeasureText(DataGridView1.Columns("onoff").HeaderText, headerFont).Width + LogicalToDeviceUnits(28)
            Dim serverHeaderWidth As Integer = TextRenderer.MeasureText(DataGridView1.Columns("servername").HeaderText, headerFont).Width + LogicalToDeviceUnits(28)
            Dim webhookMinWidth As Integer = LogicalToDeviceUnits(200)
            Dim rowHeaderWidth As Integer = If(DataGridView1.RowHeadersVisible, DataGridView1.RowHeadersWidth, 0)
            requiredGridWidth = rowHeaderWidth + onoffHeaderWidth + serverHeaderWidth + webhookMinWidth + SystemInformation.VerticalScrollBarWidth
        End If

        Dim tabsRequiredWidth As Integer = LogicalToDeviceUnits(64)
        For Each tabPage As TabPage In TabControl1.TabPages
            tabsRequiredWidth += TextRenderer.MeasureText(tabPage.Text, TabControl1.Font).Width
        Next

        Dim requiredInnerWidth As Integer = Math.Max(
            Math.Max(requiredHeaderWidth, requiredLabel2Width),
            Math.Max(requiredPathWidth, Math.Max(requiredGridWidth, tabsRequiredWidth)))

        ' 送信コントロールタブ全体も最小サイズ計算に含める (Codexレビュー指摘対応。
        ' タブ側は AutoScroll 化もしているため、既定サイズでも全行へ到達できる)
        Dim sendControlPref As Size = Size.Empty
        If sendControlRoot IsNot Nothing Then
            sendControlPref = sendControlRoot.GetPreferredSize(Size.Empty)
            requiredInnerWidth = Math.Max(requiredInnerWidth,
                sendControlPref.Width + sendControlTabPage.Padding.Horizontal)
        End If

        Dim tabBorderHorizontal As Integer = If(TabPage1.ClientSize.Width > 0 AndAlso TabControl1.Width > TabPage1.ClientSize.Width,
                                                TabControl1.Width - TabPage1.ClientSize.Width,
                                                LogicalToDeviceUnits(8))
        Dim frameHorizontal As Integer = Math.Max(0, Me.Width - Me.ClientSize.Width)
        Dim requiredFormWidth As Integer = requiredInnerWidth + TabPage1.Padding.Horizontal + tabBorderHorizontal + frameHorizontal + LogicalToDeviceUnits(4)

        ' 必要最小高さを算出
        Dim headerRowHeight As Integer = Math.Max(headerLayout.GetPreferredSize(Size.Empty).Height,
                                                  Math.Max(ComboBoxLanguage.Height, If(UpdateLinkButton.Visible, updateBtnPref.Height, 0)) + LogicalToDeviceUnits(4))
        Dim label2RowHeight As Integer = label2Pref.Height + Label2.Margin.Vertical
        Dim pathRowHeight As Integer = Math.Max(pathLayout.GetPreferredSize(Size.Empty).Height,
                                                Math.Max(TextBox1.Height, button1Pref.Height) + LogicalToDeviceUnits(4))
        Dim minListBoxHeight As Integer = LogicalToDeviceUnits(120)
        Dim tabBorderVertical As Integer = If(TabPage1.ClientSize.Height > 0 AndAlso TabControl1.Height > TabPage1.ClientSize.Height,
                                              TabControl1.Height - TabPage1.ClientSize.Height,
                                              LogicalToDeviceUnits(28))
        Dim frameVertical As Integer = Math.Max(0, Me.Height - Me.ClientSize.Height)
        Dim requiredFormHeight As Integer = headerRowHeight + label2RowHeight + pathRowHeight + minListBoxHeight + ListBox1.Margin.Vertical + TabPage1.Padding.Vertical + tabBorderVertical + frameVertical
        If sendControlRoot IsNot Nothing AndAlso Not sendControlPref.IsEmpty Then
            Dim sendControlHeight As Integer = sendControlPref.Height +
                sendControlTabPage.Padding.Vertical + tabBorderVertical + frameVertical
            requiredFormHeight = Math.Max(requiredFormHeight, sendControlHeight)
        End If

        Dim workingArea As Rectangle = Screen.FromControl(Me).WorkingArea
        Dim minWidth As Integer = Math.Min(Math.Max(requiredFormWidth, LogicalToDeviceUnits(660)), workingArea.Width)
        Dim minHeight As Integer = Math.Min(Math.Max(requiredFormHeight, LogicalToDeviceUnits(340)), workingArea.Height)

        isAdjustingLayout = True
        Try
            Me.MinimumSize = New Size(minWidth, minHeight)

            If Me.WindowState = FormWindowState.Normal Then
                If Not hasUserResizedWidth Then
                    Dim targetWidth As Integer = Math.Min(Math.Max(baseFormWidth, minWidth), workingArea.Width)
                    If Me.Width <> targetWidth Then
                        Me.Width = targetWidth
                    End If
                ElseIf Me.Width < minWidth Then
                    Me.Width = minWidth
                End If
            End If
        Finally
            isAdjustingLayout = False
        End Try

        headerLayout.PerformLayout()
        pathLayout.PerformLayout()
        rootLayout.PerformLayout()
        Me.PerformLayout()
    End Sub

    Private Sub SuspendFormLayouts()
        Me.SuspendLayout()
        TabControl1.SuspendLayout()
        TabPage1.SuspendLayout()
        rootLayout.SuspendLayout()
        headerLayout.SuspendLayout()
        pathLayout.SuspendLayout()
    End Sub

    Private Sub ResumeFormLayouts()
        pathLayout.ResumeLayout(True)
        headerLayout.ResumeLayout(True)
        rootLayout.ResumeLayout(True)
        TabPage1.ResumeLayout(True)
        TabControl1.ResumeLayout(True)
        Me.ResumeLayout(True)
    End Sub

    Protected Overrides Sub OnResizeEnd(e As EventArgs)
        MyBase.OnResizeEnd(e)
        If Not isInitializing AndAlso Not isAdjustingLayout AndAlso Me.WindowState = FormWindowState.Normal Then
            hasUserResizedWidth = True
        End If
    End Sub

    Protected Overrides Sub OnDpiChanged(e As DpiChangedEventArgs)
        MyBase.OnDpiChanged(e)
        If Not isInitializing Then
            OptimizeLayoutForCurrentLanguage()
        End If
    End Sub

    Private Function ExtractWorldNameFromLog(logFilePath As String) As String
        Try
            ' 読み取り専用でファイルを開く
            Using fs As New FileStream(logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Using reader As New StreamReader(fs)
                    ' パース本体は VrChatLogParser (hub467、セルフテスト対象) へ集約
                    Dim worldName As String = VrChatLogParser.ExtractWorldName(reader.ReadToEnd())
                    If Not String.IsNullOrEmpty(worldName) Then
                        InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("WorldNameDetectedMessage") & ": " & worldName))
                        Return worldName
                    End If
                End Using
            End Using
        Catch ex As Exception
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("LogParsingErrorMessage") & ": " & ex.Message))
        End Try

        Return String.Empty
    End Function

    ''' <summary>
    ''' Discord Webhook へ1枚送信する中核処理。成否を SendResult で返す
    ''' (失敗時は呼び出し側が永続リトライキューへ入れる)。
    ''' 画像は DiscordImagePreparer で添付上限に合わせて変換する (decision26)。
    ''' Pro版フックでフォーラム投稿先 (decision18) や追加Embed (decision28) を差し込める。
    ''' </summary>
    Friend Async Function SendToDiscordCoreAsync(context As SendContext) As Task(Of SendResult)
        Dim result As SendResult
        Try
            If ProSendHook IsNot Nothing Then
                context = ProSendHook(context)
            End If

            Dim imagePath As String = context.ImagePaths(0)
            Dim captureTime As String = context.CaptureTime.ToString("yyyy-MM-dd HH:mm:ss")

            Dim fields As New List(Of Object) From {
                New With {Key .name = GetLocalizedString("WorldNameLabel"), Key .value = context.WorldName, Key .inline = True},
                New With {Key .name = GetLocalizedString("CaptureTimeLabel"), Key .value = captureTime, Key .inline = True}
            }
            For Each extra In context.ExtraEmbedFields
                If Not String.IsNullOrEmpty(extra.Value) Then
                    fields.Add(New With {Key .name = extra.Name, Key .value = extra.Value, Key .inline = extra.Inline})
                End If
            Next

            Dim payload As New Dictionary(Of String, Object) From {
                {"content", GetLocalizedString("NewImageUploadedMessage")},
                {"embeds", New Object() {
                    New With {
                        Key .title = GetLocalizedString("ImageInformationTitle"),
                        Key .fields = fields.ToArray()
                    }
                }}
            }
            If Not String.IsNullOrEmpty(context.ThreadName) Then
                ' フォーラムチャンネルへ日付別スレッドを新規作成して投稿 (Pro版)
                payload("thread_name") = context.ThreadName
            End If

            Dim prepared = DiscordImagePreparer.Prepare(
                imagePath, DiscordImagePreparer.DiscordFileSizeLimitBytes, Compression.Checked)
            If Not prepared.OriginalUnchangedVerified Then
                ' hub452: 「送信時だけ変換・元ファイル不変」の前提が崩れたら送らない
                ' (結果不明として扱われ、自動再送されず手動再送に委ねられる)
                Throw New InvalidOperationException("OriginalFileChangedDuringPrepare")
            End If
            If prepared.WasConverted Then
                ' hub291: 送信専用コピーを縮小・圧縮したときだけ、変換前後サイズと品質をログへ残す (原画は不変)
                Dim conversionLog As String = DiscordImagePreparer.DescribeConversion(prepared)
                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("ImageCompressedMessage") & ": " & conversionLog))
            End If

            Dim requestUrl As String = context.WebhookUrl
            Dim separator As String = If(requestUrl.Contains("?"), "&", "?")
            If Not String.IsNullOrEmpty(context.ThreadId) Then
                requestUrl &= separator & "thread_id=" & Uri.EscapeDataString(context.ThreadId)
                separator = "&"
            End If
            If Not String.IsNullOrEmpty(context.ThreadName) OrElse Not String.IsNullOrEmpty(context.ThreadId) Then
                ' スレッドIDを応答から取得するため wait=true で送る
                requestUrl &= separator & "wait=true"
            End If

            ' hub369: 送信は通常1回。失敗は HTTP ステータス別に理由を表示し、
            ' 429 (レート制限) のときだけ、Retry-After ヘッダー (無ければ応答ボディの
            ' retry_after、どちらも無ければ既定待機) を守って1回だけ自動再送する。
            ' 401/404 等の恒常的エラーは再送しない (DiscordSendRetryPolicy)。
            ' 送信ごとに MultipartFormDataContent を作り直す (送信済みの内容は再利用できないため)。
            Dim attempt As Integer = 0
            Dim sendCompleted As Boolean = False
            While Not sendCompleted
                attempt += 1
                Dim boundary As String = "----WebKitFormBoundary" & DateTime.Now.Ticks.ToString("x") & attempt.ToString()
                Using multipartContent = New MultipartFormDataContent(boundary)
                    multipartContent.Add(
                        New StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json"),
                        "payload_json")
                    Dim fileContent As New ByteArrayContent(prepared.Bytes)
                    fileContent.Headers.ContentType =
                        New System.Net.Http.Headers.MediaTypeHeaderValue(prepared.ContentType)
                    multipartContent.Add(fileContent, "file", prepared.FileName)

                    Dim response = Await httpClient.PostAsync(requestUrl, multipartContent)
                    Dim responseBody As String = Await response.Content.ReadAsStringAsync()
                    If response.IsSuccessStatusCode Then
                        InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("DiscordSendSuccessMessage") & ": " & context.ServerName & " - " & context.WorldName))
                        result = SendResult.Ok(CInt(response.StatusCode), responseBody)
                        sendCompleted = True
                    Else
                        Dim failureText As String = DiscordSendRetryPolicy.FormatFailure(CInt(response.StatusCode), responseBody)
                        InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("DiscordSendFailureMessage") & ": " & context.ServerName & " - " & failureText))
                        result = SendResult.FromHttpStatus(response.StatusCode, responseBody)
                        result.Message = failureText
                        If DiscordSendRetryPolicy.ShouldAutoRetry(response.StatusCode) AndAlso
                           attempt <= DiscordSendRetryPolicy.MaxAutoRetries Then
                            Dim retryDelay As TimeSpan = DiscordSendRetryPolicy.ResolveRetryDelay(response.Headers.RetryAfter, responseBody)
                            Dim retryNotice As String = "Discord 429: " & retryDelay.TotalSeconds.ToString("0.##") & "秒待って自動再送します (1回のみ)"
                            InvokeIfRequired(Sub() ListBox1.Items.Add(retryNotice))
                            Await Task.Delay(retryDelay)
                        Else
                            sendCompleted = True
                        End If
                    End If
                End Using
            End While
        Catch ex As Exception
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("DiscordSendErrorMessage") & ": " & context.ServerName & " - " & ex.Message))
            result = SendResult.FromException(ex)
        End Try

        If ProAfterSend IsNot Nothing Then
            Try
                ProAfterSend.Invoke(context, result)
            Catch
                ' Pro版の後処理失敗で送信結果を変えない
            End Try
        End If
        Return result
    End Function

    Private Sub LoadDataGridView()
        Dim filePath As String = Path.Combine(appDataPath, "DataGridViewData.json")
        Dim dataTable As New DataTable()
        ' DataTableの列を明示的に定義
        dataTable.Columns.Add("onoff", GetType(Boolean))
        dataTable.Columns.Add("servername", GetType(String))
        dataTable.Columns.Add("WebHookURL", GetType(String))

        Dim needsMigration As Boolean = False
        If File.Exists(filePath) Then
            Try
                Dim jsonData As String = File.ReadAllText(filePath)
                Dim rows = JsonConvert.DeserializeObject(Of List(Of Dictionary(Of String, Object)))(jsonData)
                If rows IsNot Nothing Then
                    For Each row In rows
                        Dim dataRow = dataTable.NewRow()
                        dataRow("onoff") = Convert.ToBoolean(row("onoff"))
                        dataRow("servername") = Convert.ToString(row("servername"))
                        Dim storedUrl As String = Convert.ToString(row("WebHookURL"))
                        ' 旧形式の平文はそのまま読み込み、DPAPI暗号化へ移行する (decision25)
                        If Not String.IsNullOrEmpty(storedUrl) AndAlso
                           Not WebhookSecretProtector.IsProtected(storedUrl) Then
                            needsMigration = True
                        End If
                        ' 復号できない暗号文は空へ潰さず暗号文のまま保持する
                        ' (保存し直しても消えず、元の環境で開けば復旧できる)
                        dataRow("WebHookURL") = If(
                            WebhookSecretProtector.IsUndecryptable(storedUrl),
                            storedUrl, WebhookSecretProtector.Unprotect(storedUrl))
                        dataTable.Rows.Add(dataRow)
                    Next
                End If
            Catch
                ' 破損した設定で起動を止めない。元ファイルは退避してから
                ' 空として扱い、次回保存での上書き消失を防ぐ。
                SettingsFileGuard.BackupCorruptFile(filePath)
                dataTable.Clear()
            End Try
        End If

        DataGridView1.DataSource = dataTable
        UpdateDataGridViewLanguage()

        If needsMigration Then
            ' 平文で保存されていた既存設定を、値を変えずに暗号化形式へ書き換える
            SaveDataGridView()
        End If
    End Sub


    Private Sub SaveDataGridView()
        Dim dataTable As New DataTable()
        ' DataTableの列を明示的に定義
        dataTable.Columns.Add("onoff", GetType(Boolean))
        dataTable.Columns.Add("servername", GetType(String))
        dataTable.Columns.Add("WebHookURL", GetType(String))
        For Each row As DataGridViewRow In DataGridView1.Rows
            If Not row.IsNewRow Then
                Dim dataRow As DataRow = dataTable.NewRow()
                dataRow("onoff") = row.Cells("onoff").Value
                dataRow("servername") = row.Cells("servername").Value
                ' Webhook URL は DPAPI で暗号化して保存する (decision25)
                dataRow("WebHookURL") = WebhookSecretProtector.Protect(
                    Convert.ToString(row.Cells("WebHookURL").Value))
                dataTable.Rows.Add(dataRow)
            End If
        Next
        Dim jsonData As String = JsonConvert.SerializeObject(dataTable, Formatting.Indented)
        Dim filePath As String = Path.Combine(appDataPath, "DataGridViewData.json")
        ' 一時ファイル経由の原子的保存 (書き込み途中の破損防止)。
        ' Protect は暗号化済み値をそのまま返すため、復号できない暗号文も保持される。
        SettingsFileGuard.WriteAllTextAtomic(filePath, jsonData)
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        MyBase.OnFormClosing(e)
        ' リソースの解放
        If watcher IsNot Nothing Then
            watcher.Dispose()
        End If
        If httpClient IsNot Nothing Then
            httpClient.Dispose()
        End If
        ShutdownSendControl()
        ' DataGridViewの内容をセーブ
        SaveDataGridView()
    End Sub

    Private Sub Compression_CheckedChanged(sender As Object, e As EventArgs) Handles Compression.CheckedChanged
        If isInitializing Then
            Return
        End If
        SaveSettings("Compression", Compression.Checked.ToString())
    End Sub
End Class

