Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading.Tasks
Imports Windows.ApplicationModel
Imports Windows.Storage

''' <summary>
''' MSIX (Microsoft Store) パッケージ実行時の起動登録まわり。
'''
''' 従来版 (MSI/ZIP) のスタートアップ登録はインストーラーが
''' スタートアップフォルダへのショートカット作成で行う
''' (CustomActionProject/Installer1.vb)。MSIX ではその方法が使えないため、
''' Package.appxmanifest の desktop:StartupTask 宣言
''' (TaskId = <see cref="StartupTaskId"/>) をこのクラス経由で有効/無効化する。
''' パッケージ外実行では何もしない (従来動作をそのまま維持する)。
''' </summary>
Friend Module PackageStartup

    ''' <summary>Package.appxmanifest の desktop:StartupTask TaskId と一致させること。</summary>
    Friend Const StartupTaskId As String = "VSDStartupTask"

    Private Const APPMODEL_ERROR_NO_PACKAGE As Integer = 15700

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Function GetCurrentPackageFullName(ByRef packageFullNameLength As Integer,
                                               packageFullName As StringBuilder) As Integer
    End Function

    Private _isPackaged As Boolean?

    ''' <summary>MSIX パッケージとして実行されているか。</summary>
    Friend ReadOnly Property IsPackaged As Boolean
        Get
            If Not _isPackaged.HasValue Then
                Dim length As Integer = 0
                Dim result As Integer = GetCurrentPackageFullName(length, Nothing)
                ' パッケージ外では APPMODEL_ERROR_NO_PACKAGE が返る。
                _isPackaged = (result <> APPMODEL_ERROR_NO_PACKAGE)
            End If
            Return _isPackaged.Value
        End Get
    End Property

    ''' <summary>
    ''' 現在の StartupTask 状態。パッケージ外・取得失敗時は Nothing。
    ''' </summary>
    Friend Async Function GetStartupTaskStateAsync() As Task(Of StartupTaskState?)
        If Not IsPackaged Then Return Nothing
        Try
            Dim task As StartupTask = Await StartupTask.GetAsync(StartupTaskId)
            Return task.State
        Catch
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' StartupTask の有効/無効を切り替える。結果の状態を返す
    ''' (パッケージ外・失敗時は Nothing)。
    ''' ユーザーが Windows の設定で無効化している場合 (DisabledByUser) は
    ''' アプリからは再有効化できないため、その状態がそのまま返る。
    ''' </summary>
    Friend Async Function SetStartupTaskEnabledAsync(enabled As Boolean) As Task(Of StartupTaskState?)
        If Not IsPackaged Then Return Nothing
        Try
            Dim task As StartupTask = Await StartupTask.GetAsync(StartupTaskId)
            If enabled Then
                Return Await task.RequestEnableAsync()
            Else
                task.Disable()
                Return task.State
            End If
        Catch
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 設定ファイルの保存フォルダ。
    ''' 従来版は %AppData%\VRChat_Screenshot_Discord。
    ''' MSIX パッケージ実行時は Environment.GetFolderPath(ApplicationData) が
    ''' 空文字を返し、そのまま Path.Combine すると起動時例外になる
    ''' (win-vm 実機検証で確認) ため、パッケージ専用の
    ''' ApplicationData.Current.LocalFolder 配下を使う。
    ''' アンインストールで設定も一緒に消える。
    ''' </summary>
    Friend Function SettingsFolderPath() As String
        If IsPackaged Then
            Try
                Return IO.Path.Combine(ApplicationData.Current.LocalFolder.Path,
                                       "VRChat_Screenshot_Discord")
            Catch
                ' LocalFolder が取れない場合は下のフォールバックへ
            End Try
        End If
        Dim roaming As String =
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        If String.IsNullOrEmpty(roaming) Then
            roaming = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        End If
        If String.IsNullOrEmpty(roaming) Then
            roaming = IO.Path.GetTempPath()
        End If
        Return IO.Path.Combine(roaming, "VRChat_Screenshot_Discord")
    End Function

    ''' <summary>
    ''' VRChat ログフォルダ (%UserProfile%\AppData\LocalLow\VRChat\VRChat)。
    ''' 従来の LocalApplicationData.Replace("Local", "LocalLow") は
    ''' MSIX 仮想化パスでは壊れる可能性があるため、ユーザープロファイルから組み立てる。
    ''' パッケージ外でも同じ実パスになる。
    ''' </summary>
    Friend Function VrChatLogFolderPath() As String
        Dim profile As String = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        If String.IsNullOrEmpty(profile) Then
            profile = Environment.GetEnvironmentVariable("USERPROFILE")
        End If
        If String.IsNullOrEmpty(profile) Then
            Return IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).Replace("Local", "LocalLow"),
                "VRChat", "VRChat")
        End If
        Return IO.Path.Combine(profile, "AppData", "LocalLow", "VRChat", "VRChat")
    End Function

End Module
