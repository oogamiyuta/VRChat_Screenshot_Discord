Imports System.Windows.Forms
Imports Windows.ApplicationModel

''' <summary>
''' MSIX パッケージ実行時だけ表示する「Windows 起動時に自動起動」チェック。
''' 従来版 (MSI/ZIP) ではインストーラーがスタートアップ登録を担当するため、
''' パッケージ外では表示せず、従来動作を変えない。
''' UI は SendControl と同じくコードから追加する (Designer は従来のまま)。
''' </summary>
Partial Class Form1

    Private chkStartupTask As CheckBox
    Private isUpdatingStartupTaskCheck As Boolean = False

    ''' <summary>Form1_Load から呼ぶ。パッケージ外では何もしない。</summary>
    Friend Sub InitializePackageStartup()
        If Not PackageStartup.IsPackaged Then Return

        chkStartupTask = New CheckBox() With {
            .Name = "chkStartupTask",
            .AutoSize = True,
            .Anchor = AnchorStyles.Left,
            .Margin = New Padding(0, 2, 12, 2),
            .Text = GetLocalizedString("StartupTaskCheckboxText")
        }
        AddHandler chkStartupTask.CheckedChanged, AddressOf ChkStartupTask_CheckedChanged
        ' headerLayout の列1 (伸縮スペーサー) の左端に置く。
        headerLayout.Controls.Add(chkStartupTask, 1, 0)

        RefreshStartupTaskCheck()
    End Sub

    ''' <summary>言語切り替え時に UpdateUIForLanguage から呼ぶ。</summary>
    Friend Sub RefreshPackageStartupText()
        If chkStartupTask IsNot Nothing Then
            chkStartupTask.Text = GetLocalizedString("StartupTaskCheckboxText")
        End If
    End Sub

    Private Async Sub RefreshStartupTaskCheck()
        Dim state As StartupTaskState? = Await PackageStartup.GetStartupTaskStateAsync()
        If chkStartupTask Is Nothing OrElse IsDisposed Then Return
        isUpdatingStartupTaskCheck = True
        Try
            chkStartupTask.Checked = state.HasValue AndAlso
                (state.Value = StartupTaskState.Enabled OrElse
                 state.Value = StartupTaskState.EnabledByPolicy)
            ' ポリシー/ユーザー設定で固定されている場合はアプリから変更できない。
            chkStartupTask.Enabled = state.HasValue AndAlso
                state.Value <> StartupTaskState.DisabledByUser AndAlso
                state.Value <> StartupTaskState.EnabledByPolicy AndAlso
                state.Value <> StartupTaskState.DisabledByPolicy
        Finally
            isUpdatingStartupTaskCheck = False
        End Try
    End Sub

    Private Async Sub ChkStartupTask_CheckedChanged(sender As Object, e As EventArgs)
        If isUpdatingStartupTaskCheck OrElse chkStartupTask Is Nothing Then Return
        Dim desired As Boolean = chkStartupTask.Checked
        Dim state As StartupTaskState? =
            Await PackageStartup.SetStartupTaskEnabledAsync(desired)
        If IsDisposed Then Return
        ' 実際の状態に表示を合わせ直す (設定で無効化されている場合など)。
        RefreshStartupTaskCheck()
        If state.HasValue Then
            InvokeIfRequired(Sub() ListBox1.Items.Add(
                GetLocalizedString(If(state.Value = StartupTaskState.Enabled,
                                      "StartupTaskEnabledMessage",
                                      "StartupTaskDisabledMessage"))))
        End If
    End Sub

End Class
