Imports System.Configuration
Imports System.Drawing.Imaging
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
    Private appDataPath As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VRChat_Screenshot_Discord")
    Private configFilePath As String = Path.Combine(appDataPath, "VRChat_Screenshot_Discord.dll.config")
    Private configMap As New ExeConfigurationFileMap() With {.ExeConfigFilename = configFilePath}
    Private config As Configuration = ConfigurationManager.OpenMappedExeConfiguration(configMap, ConfigurationUserLevel.None)
    Private isInitializing As Boolean = True
    Private isAdjustingLayout As Boolean = False
    Private hasUserResizedWidth As Boolean = False
    Private baseFormWidth As Integer = 0
    Private latestGitHubVersion As String = String.Empty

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

            ' UIを初期化（テキストおよび動的レイアウト最適化）
            UpdateUIForLanguage()
        Finally
            isInitializing = False
        End Try

        ' GitHubのバージョンチェック
        CheckGitHubVersion()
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

    Private Async Sub Button1_Click(sender As Object, e As EventArgs) Handles Button1.Click
        Dim folderPath As String = TextBox1.Text
        Dim webhookUrls As New List(Of String)

        ' DataGridView1 から WebhookUrl を取得
        For Each row As DataGridViewRow In DataGridView1.Rows
            If Not row.IsNewRow AndAlso CBool(row.Cells("onoff").Value) Then
                webhookUrls.Add(row.Cells("WebHookURL").Value.ToString())
            End If
        Next

        If String.IsNullOrWhiteSpace(folderPath) OrElse webhookUrls.Count = 0 Then
            MessageBox.Show(GetLocalizedString("FolderPathInputMessage"))
            Return
        End If

        If Not Directory.Exists(folderPath) Then
            MessageBox.Show(GetLocalizedString("FolderNotExistMessage"))
            Return
        End If

        SaveSettings("FolderPath", folderPath)
        ' WebhookUrl の保存は DataGridView1 の内容に基づいて行う必要があります

        watcher = New FileSystemWatcher()
        watcher.Path = folderPath
        watcher.Filter = "*.png"
        watcher.IncludeSubdirectories = True
        watcher.NotifyFilter = NotifyFilters.FileName Or NotifyFilters.CreationTime
        AddHandler watcher.Created, AddressOf OnNewImageCreated
        watcher.EnableRaisingEvents = True

        InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("StartWatchingMessage") & ": " & folderPath))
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

        ' 画像が追加された際にログファイルを確認し、ワールド名を抽出
        Try
            ' 書き込み中ファイルを送らないよう、PNG の書き込み完了を待ってから処理する
            If Not Await FileReadyWaiter.WaitForFileReadyAsync(e.FullPath) Then
                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("FileNotReadyMessage") & ": " & e.FullPath))
                Return
            End If

            Dim baseLogFolder As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).Replace("Local", "LocalLow"), "VRChat", "VRChat")

            If Not Directory.Exists(baseLogFolder) Then
                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("LogFolderNotFoundMessage") & ": " & baseLogFolder))
                Return
            End If

            Dim logFiles = Directory.GetFiles(baseLogFolder, "output_log_*.txt", SearchOption.AllDirectories)

            If logFiles.Length = 0 Then
                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("LogFilesNotFoundMessage")))
                Return
            End If

            Dim latestLogFile = logFiles.OrderByDescending(Function(f) New FileInfo(f).LastWriteTime).FirstOrDefault()

            If latestLogFile IsNot Nothing Then
                Dim worldName As String = ExtractWorldNameFromLog(latestLogFile)
                If Not String.IsNullOrEmpty(worldName) Then
                    ' DataGridView1 から WebhookUrl を取得して送信
                    For Each row As DataGridViewRow In DataGridView1.Rows
                        If Not row.IsNewRow AndAlso CBool(row.Cells("onoff").Value) Then
                            Dim serverName As String = row.Cells("servername").Value.ToString()
                            Dim webhookUrl As String = row.Cells("WebHookURL").Value.ToString()
                            Await SendToDiscord(webhookUrl, worldName, e.FullPath, serverName)
                        End If
                    Next
                End If
            End If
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
                    Dim lines = reader.ReadToEnd().Split(Environment.NewLine)
                    For Each line In lines.Reverse()
                        If line.Contains("Entering Room:") Then
                            Dim match = Regex.Match(line, "Entering Room: (.+)")
                            If match.Success Then
                                Dim worldName = match.Groups(1).Value
                                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("WorldNameDetectedMessage") & ": " & worldName))
                                Return worldName
                            End If
                        End If
                    Next
                End Using
            End Using
        Catch ex As Exception
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("LogParsingErrorMessage") & ": " & ex.Message))
        End Try

        Return String.Empty
    End Function

    Private Async Function SendToDiscord(webhookUrl As String, worldName As String, imagePath As String, serverName As String) As Task
        Try
            Dim captureTime As String = File.GetCreationTime(imagePath).ToString("yyyy-MM-dd HH:mm:ss")

            ' JSON形式で送信内容を構築
            Dim jsonPayload As New With {
                Key .content = GetLocalizedString("NewImageUploadedMessage"),
                Key .embeds = New Object() {
                    New With {
                        Key .title = GetLocalizedString("ImageInformationTitle"),
                        Key .fields = New Object() {
                            New With {Key .name = GetLocalizedString("WorldNameLabel"), Key .value = worldName, Key .inline = True},
                            New With {Key .name = GetLocalizedString("CaptureTimeLabel"), Key .value = captureTime, Key .inline = True}
                        }
                    }
                }
            }

            Dim jsonString As String = JsonConvert.SerializeObject(jsonPayload)
            Dim content = New StringContent(jsonString, Encoding.UTF8, "application/json")

            ' リクエストの作成
            Dim boundary As String = "----WebKitFormBoundary" & DateTime.Now.Ticks.ToString("x")
            Dim multipartContent = New MultipartFormDataContent(boundary)
            multipartContent.Add(content, "payload_json")

            ' 画像の容量
            Dim originalFileSize As Long = New FileInfo(imagePath).Length
            ' Discordの上限容量
            Dim targetFileSize As Long = 10 * 1024 * 1024 ' 10MB

            ' Discordの上限を超えたら画像を圧縮する(チェックボックスがONのとき)
            If originalFileSize > targetFileSize And Compression.Checked = True Then
                ' 初期圧縮率は100%
                Dim quality As Long = 100

                ' 圧縮率の決め打ちで圧縮をかける(処理は少ないが，画質の劣化が激しい)
                ' Using originalImage As Image = Image.FromFile(imagePath)
                '     ' https://qiita.com/sonoshou/items/4e7d58ee3124973085bc
                '     quality = ((targetFileSize / 1024) / Math.Sqrt(3 * originalImage.Width * originalImage.Height)) * 100
                '     Dim jpegEncoder As ImageCodecInfo = ImageCodecInfo.GetImageDecoders().First(Function(c) c.FormatID = ImageFormat.Jpeg.Guid)
                '     Dim encoderParams As New EncoderParameters(1)
                '     encoderParams.Param(0) = New EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality)

                '     ' メモリストリームに書き出して添付する
                '     Using ms As New MemoryStream()
                '         originalImage.Save(ms, jpegEncoder, encoderParams)
                '         ms.Seek(0, SeekOrigin.Begin)

                '         ' 圧縮した画像を添付する
                '         multipartContent.Add(New ByteArrayContent(ms.ToArray()), "file", Path.GetFileName(imagePath))

                '         ' デバッグ用メッセージ
                '         ' 圧縮後のファイルサイズを取得
                '         ' Dim compressedFileSize As Long = ms.Length
                '         ' InvokeIfRequired(Sub() ListBox1.Items.Add("originalImage: " & Math.Floor(originalFileSize / 10e5 * 100) / 100 & "MB compressedImage: " & Math.Floor(compressedFileSize / 10e5 * 100) / 100 & "MB quality: " & quality & "%"))
                '     End Using
                ' End Using


                ' ' 圧縮後のファイルサイズによって２部探索で圧縮率を決定する
                Dim minQuality As Long = 10
                Dim maxQuality As Long = 100
                Dim jpegEncoder As ImageCodecInfo = ImageCodecInfo.GetImageDecoders().First(Function(c) c.FormatID = ImageFormat.Jpeg.Guid)

                Using originalImage As Image = Image.FromFile(imagePath)

                    ' 二分探索で最適な品質を探す
                    While minQuality <= maxQuality
                        Dim midQuality As Long = (minQuality + maxQuality) / 2

                        Dim encoderParams As New EncoderParameters(1)
                        encoderParams.Param(0) = New EncoderParameter(System.Drawing.Imaging.Encoder.Quality, midQuality)

                        Using ms As New MemoryStream()
                            originalImage.Save(ms, jpegEncoder, encoderParams)
                            Dim fileSize As Long = ms.Length

                            If fileSize <= targetFileSize Then
                                quality = midQuality
                                minQuality = midQuality + 1
                            Else
                                maxQuality = midQuality - 1
                            End If
                        End Using
                    End While

                    ' 最適な品質で保存
                    Dim finalParams As New EncoderParameters(1)
                    finalParams.Param(0) = New EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality)

                    ' メモリストリームに書き出して添付する
                    Using ms As New MemoryStream()
                        originalImage.Save(ms, jpegEncoder, finalParams)
                        ms.Seek(0, SeekOrigin.Begin)

                        ' 圧縮した画像を添付する
                        multipartContent.Add(New ByteArrayContent(ms.ToArray()), "file", Path.GetFileName(imagePath))

                        ' デバッグ用メッセージ
                        ' 圧縮後のファイルサイズを取得
                        ' Dim compressedFileSize As Long = ms.Length
                        ' InvokeIfRequired(Sub() ListBox1.Items.Add("originalImage: " & Math.Floor(originalFileSize / 10e5 * 100) / 100 & "MB compressedImage: " & Math.Floor(compressedFileSize / 10e5 * 100) / 100 & "MB quality: " & quality & "%"))
                    End Using

                End Using

            Else
                ' 画像を添付する
                multipartContent.Add(New ByteArrayContent(File.ReadAllBytes(imagePath)), "file", Path.GetFileName(imagePath))
            End If

            Dim response = Await httpClient.PostAsync(webhookUrl, multipartContent)
            If response.IsSuccessStatusCode Then
                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("DiscordSendSuccessMessage") & ": " & serverName & " - " & worldName))
            Else
                InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("DiscordSendFailureMessage") & ": " & serverName & " - " & response.StatusCode))
            End If
        Catch ex As Exception
            InvokeIfRequired(Sub() ListBox1.Items.Add(GetLocalizedString("DiscordSendErrorMessage") & ": " & serverName & " - " & ex.Message))
        End Try
    End Function

    Private Sub LoadDataGridView()
        Dim filePath As String = Path.Combine(appDataPath, "DataGridViewData.json")
        Dim dataTable As New DataTable()
        ' DataTableの列を明示的に定義
        dataTable.Columns.Add("onoff", GetType(Boolean))
        dataTable.Columns.Add("servername", GetType(String))
        dataTable.Columns.Add("WebHookURL", GetType(String))

        If File.Exists(filePath) Then
            Dim jsonData As String = File.ReadAllText(filePath)
            Dim rows = JsonConvert.DeserializeObject(Of List(Of Dictionary(Of String, Object)))(jsonData)
            For Each row In rows
                Dim dataRow = dataTable.NewRow()
                dataRow("onoff") = Convert.ToBoolean(row("onoff"))
                dataRow("servername") = Convert.ToString(row("servername"))
                dataRow("WebHookURL") = Convert.ToString(row("WebHookURL"))
                dataTable.Rows.Add(dataRow)
            Next
        End If

        DataGridView1.DataSource = dataTable
        UpdateDataGridViewLanguage()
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
                dataRow("WebHookURL") = row.Cells("WebHookURL").Value
                dataTable.Rows.Add(dataRow)
            End If
        Next
        Dim jsonData As String = JsonConvert.SerializeObject(dataTable, Formatting.Indented)
        Dim filePath As String = Path.Combine(appDataPath, "DataGridViewData.json")
        If Not Directory.Exists(appDataPath) Then
            Directory.CreateDirectory(appDataPath)
        End If
        File.WriteAllText(filePath, jsonData)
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

