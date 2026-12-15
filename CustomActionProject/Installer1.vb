Imports System.ComponentModel
Imports System.Configuration.Install
Imports System.Globalization
Imports System.Windows.Forms

<RunInstaller(True)>
Public Class Installer1
    Inherits Installer

    ' スタートアップ登録の扱い
    Private Enum StartupAction
        Add
        Remove
        Leave
    End Enum

    Public Overrides Sub Install(stateSaver As IDictionary)
        MyBase.Install(stateSaver)

        Select Case DecideStartupAction()
            Case StartupAction.Add
                AddToStartup()
            Case StartupAction.Remove
                RemoveFromStartup()
            Case StartupAction.Leave
                ' 既存のスタートアップ登録には触らない(サイレント時の既定)
        End Select
    End Sub

    ' 判定順序:
    ' 1. ADDSTARTUPプロパティが明示されていればそれに従い、確認ダイアログは出さない
    '    (例: msiexec /i VSD_x64_Setup.msi /qn ADDSTARTUP=1)
    ' 2. 未指定で対話UI(UILevel=5)のときだけ従来どおり確認ダイアログを出す
    ' 3. 未指定でサイレント/基本/縮小UI(UILevel<5、または取得不可)のときは
    '    ダイアログを出さず、既存登録にも触らない。サイレントインストールが
    '    ダイアログ待ちでハングするのを防ぐための安全側の既定。
    Private Function DecideStartupAction() As StartupAction
        Dim addStartup As String = GetParameter("addstartup")
        If IsTrueValue(addStartup) Then Return StartupAction.Add
        If IsFalseValue(addStartup) Then Return StartupAction.Remove

        Dim uiLevel As Integer
        If Not Integer.TryParse(GetParameter("uilevel"), uiLevel) Then Return StartupAction.Leave
        If uiLevel < 5 Then Return StartupAction.Leave

        ' OSの言語を取得
        Dim currentCulture As CultureInfo = CultureInfo.CurrentUICulture
        Dim message As String
        Dim title As String

        ' 言語に基づいてメッセージを設定
        Select Case currentCulture.TwoLetterISOLanguageName
            Case "ja"
                message = "スタートアップに追加しますか？"
                title = "スタートアップの設定"
            Case "ko"
                message = "시작 프로그램에 추가하시겠습니까?"
                title = "시작 프로그램 설정"
            Case "zh"
                message = "是否添加到启动项？"
                title = "启动项设置"
            Case Else
                message = "Do you want to add to startup?"
                title = "Startup Settings"
        End Select

        ' メッセージボックスを表示
        ' 「いいえ」は「追加しない」であり、既存のスタートアップ登録を
        ' 解除する意味ではない(アップグレード/再インストール時に
        ' 既存登録を勝手に消さない)。解除はADDSTARTUP=0明示時のみ。
        Dim result As DialogResult = MessageBox.Show(message, title, MessageBoxButtons.YesNo)
        If result = DialogResult.Yes Then
            Return StartupAction.Add
        Else
            Return StartupAction.Leave
        End If
    End Function

    Private Function GetParameter(name As String) As String
        If Context Is Nothing OrElse Context.Parameters Is Nothing Then Return String.Empty
        Dim value As String = Context.Parameters(name)
        If value Is Nothing Then Return String.Empty
        Return value.Trim()
    End Function

    Private Shared Function IsTrueValue(value As String) As Boolean
        Select Case value.ToLowerInvariant()
            Case "1", "true", "yes"
                Return True
            Case Else
                Return False
        End Select
    End Function

    Private Shared Function IsFalseValue(value As String) As Boolean
        Select Case value.ToLowerInvariant()
            Case "0", "false", "no"
                Return True
            Case Else
                Return False
        End Select
    End Function

    Private Function GetTargetPath() As String
        Dim targetDir As String = GetParameter("targetdir")
        If String.IsNullOrWhiteSpace(targetDir) Then Return String.Empty
        Return IO.Path.Combine(targetDir, "VRChat_Screenshot_Discord.exe")
    End Function

    Private Shared Function GetShortcutPath() As String
        Dim startupPath As String = Environment.GetFolderPath(Environment.SpecialFolder.Startup)
        Return IO.Path.Combine(startupPath, "VRChat_Screenshot_Discord.lnk")
    End Function

    Private Sub AddToStartup()
        Try
            Dim targetPath As String = GetTargetPath()
            If targetPath = String.Empty OrElse Not IO.File.Exists(targetPath) Then
                LogMessage("VSD: startup shortcut skipped (target exe not found: " & targetPath & ")")
                Return
            End If

            Dim shell As Object = CreateObject("WScript.Shell")
            Dim shortcut As Object = shell.CreateShortcut(GetShortcutPath())
            shortcut.TargetPath = targetPath
            shortcut.WorkingDirectory = IO.Path.GetDirectoryName(targetPath)
            shortcut.Save()
        Catch ex As Exception
            ' スタートアップ登録は任意機能。失敗でインストール自体を失敗させない。
            LogMessage("VSD: failed to add startup shortcut: " & ex.Message)
        End Try
    End Sub

    Private Sub RemoveFromStartup()
        Try
            Dim shortcutPath As String = GetShortcutPath()
            If Not IO.File.Exists(shortcutPath) Then Return

            ' free版とPro版でショートカット名を共有しているため、
            ' 自分のexeを指している場合だけ削除し、他版の登録は残す。
            Dim targetPath As String = GetTargetPath()
            If targetPath = String.Empty Then Return

            Dim shell As Object = CreateObject("WScript.Shell")
            Dim shortcut As Object = shell.CreateShortcut(shortcutPath)
            Dim existingTarget As String = CStr(shortcut.TargetPath)
            If String.Equals(existingTarget, targetPath, StringComparison.OrdinalIgnoreCase) Then
                IO.File.Delete(shortcutPath)
            End If
        Catch ex As Exception
            LogMessage("VSD: failed to remove startup shortcut: " & ex.Message)
        End Try
    End Sub

    Private Sub LogMessage(message As String)
        Try
            If Context IsNot Nothing Then Context.LogMessage(message)
        Catch
            ' ログ出力の失敗は無視する
        End Try
    End Sub
End Class
