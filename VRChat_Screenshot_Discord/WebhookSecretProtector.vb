Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Security.Cryptography
Imports System.Text

''' <summary>
''' Webhook URL を Windows DPAPI (System.Security.Cryptography.ProtectedData,
''' DataProtectionScope.CurrentUser) で暗号化して保存するためのヘルパー
''' (decision25 / hub351)。
'''
''' 保存形式: "dpapi:v1:" + Base64(暗号文)
''' - Protect は冪等 (既に暗号化済みの値はそのまま返す)。
''' - Unprotect は接頭辞の無い値を平文としてそのまま返す。これにより
'''   旧バージョンが平文で保存した設定ファイル (DataGridViewData.json 等) を
'''   そのまま読み込め、次回保存時に暗号化へ移行できる (既存設定を壊さない)。
''' - 復号に失敗した場合 (別ユーザー/別PCへ設定を持ち込んだ等) は例外にせず
'''   空文字を返す。呼び出し側は「未設定」として扱い、再入力を促せる。
''' ログや画面には MaskForDisplay の結果だけを出し、URL 本体は出さない。
''' </summary>
Public Module WebhookSecretProtector

    Public Const ProtectedPrefix As String = "dpapi:v1:"

    <StructLayout(LayoutKind.Sequential)>
    Private Structure DataBlob
        Public cbData As Integer
        Public pbData As IntPtr
    End Structure

    <DllImport("crypt32.dll", SetLastError:=True, CharSet:=CharSet.Unicode)>
    Private Function CryptProtectData(ByRef pDataIn As DataBlob,
                                      szDataDescr As String,
                                      ByRef pOptionalEntropy As DataBlob,
                                      pvReserved As IntPtr,
                                      pPromptStruct As IntPtr,
                                      dwFlags As Integer,
                                      ByRef pDataOut As DataBlob) As Boolean
    End Function

    <DllImport("crypt32.dll", SetLastError:=True, CharSet:=CharSet.Unicode)>
    Private Function CryptUnprotectData(ByRef pDataIn As DataBlob,
                                        ByRef ppszDataDescr As IntPtr,
                                        ByRef pOptionalEntropy As DataBlob,
                                        pvReserved As IntPtr,
                                        pPromptStruct As IntPtr,
                                        dwFlags As Integer,
                                        ByRef pDataOut As DataBlob) As Boolean
    End Function

    <DllImport("kernel32.dll")>
    Private Function LocalFree(hMem As IntPtr) As IntPtr
    End Function

    ' CRYPTPROTECT_UI_FORBIDDEN: UI を出さずに失敗させる
    Private Const CryptProtectUiForbidden As Integer = &H1

    Public Function IsProtected(value As String) As Boolean
        Return Not String.IsNullOrEmpty(value) AndAlso
               value.StartsWith(ProtectedPrefix, StringComparison.Ordinal)
    End Function

    ''' <summary>平文 URL を保存用文字列へ変換する。暗号化済み・空はそのまま。</summary>
    Public Function Protect(plainText As String) As String
        If String.IsNullOrEmpty(plainText) OrElse IsProtected(plainText) Then
            Return If(plainText, String.Empty)
        End If

        Dim plainBytes As Byte() = Encoding.UTF8.GetBytes(plainText)
        Dim cipherBytes As Byte() = CryptTransform(plainBytes, protect:=True)
        Return ProtectedPrefix & Convert.ToBase64String(cipherBytes)
    End Function

    ''' <summary>
    ''' 保存用文字列を平文へ戻す。接頭辞が無ければ旧形式の平文としてそのまま返す。
    ''' 復号失敗時は空文字 (設定が壊れたものとして再入力に委ねる)。
    ''' </summary>
    Public Function Unprotect(storedValue As String) As String
        If String.IsNullOrEmpty(storedValue) Then Return String.Empty
        If Not IsProtected(storedValue) Then Return storedValue

        Try
            Dim cipherBytes As Byte() = Convert.FromBase64String(storedValue.Substring(ProtectedPrefix.Length))
            Dim plainBytes As Byte() = CryptTransform(cipherBytes, protect:=False)
            Return Encoding.UTF8.GetString(plainBytes)
        Catch
            Return String.Empty
        End Try
    End Function

    ''' <summary>
    ''' 復号を試みる。平文 (旧形式) と空文字はそのまま成功扱い。
    ''' DPAPI 暗号文なのに復号できない場合 (別ユーザー/別PCへ設定を持ち込んだ等)
    ''' だけ False を返す。呼び出し側はこのとき暗号文を空文字で上書きせず、
    ''' 元の暗号文を保存し直して保持すること (復号失敗時の暗号文消失防止)。
    ''' </summary>
    Public Function TryUnprotect(storedValue As String, ByRef plainText As String) As Boolean
        plainText = String.Empty
        If String.IsNullOrEmpty(storedValue) Then Return True
        If Not IsProtected(storedValue) Then
            plainText = storedValue
            Return True
        End If
        Try
            Dim cipherBytes As Byte() = Convert.FromBase64String(storedValue.Substring(ProtectedPrefix.Length))
            plainText = Encoding.UTF8.GetString(CryptTransform(cipherBytes, protect:=False))
            Return True
        Catch
            plainText = String.Empty
            Return False
        End Try
    End Function

    ''' <summary>DPAPI 暗号文だがこの環境では復号できない値か。</summary>
    Public Function IsUndecryptable(storedValue As String) As Boolean
        Dim plain As String = String.Empty
        Return IsProtected(storedValue) AndAlso Not TryUnprotect(storedValue, plain)
    End Function

    ''' <summary>画面・ログ表示用のマスク。末尾4文字だけ残して識別できるようにする。</summary>
    Public Function MaskForDisplay(url As String) As String
        If String.IsNullOrEmpty(url) Then Return String.Empty
        Dim plain As String = Unprotect(url)
        If String.IsNullOrEmpty(plain) Then Return "********"
        If plain.Length <= 4 Then Return "********"
        Return "********" & plain.Substring(plain.Length - 4)
    End Function

    ''' <summary>
    ''' 送信先の同一性判定用ハッシュ (キュー重複排除・フォーラムスレッド対応付け)。
    ''' URL 本体をファイルやログに残さずに済むよう、SHA-256 の16進表記を返す。
    ''' </summary>
    Public Function IdentityHash(url As String) As String
        Dim plain As String = Unprotect(If(url, String.Empty))
        Dim hash As Byte() = SHA256.HashData(Encoding.UTF8.GetBytes(plain))
        Return Convert.ToHexString(hash).ToLowerInvariant()
    End Function

    Private Function CryptTransform(input As Byte(), protect As Boolean) As Byte()
        ' hub351: 標準の ProtectedData (DPAPI, CurrentUser) を正規の経路にする。
        ' 復号時は旧実装 (CryptProtectData P/Invoke, 説明文付き) で作られた
        ' 暗号文も読めるよう、失敗したら旧経路へフォールバックする。
        Try
            If protect Then
                Return ProtectedData.Protect(input, Nothing, DataProtectionScope.CurrentUser)
            Else
                Return ProtectedData.Unprotect(input, Nothing, DataProtectionScope.CurrentUser)
            End If
        Catch ex As CryptographicException
            If protect Then Throw
            Return LegacyCryptTransform(input, protect:=False)
        End Try
    End Function

    ''' <summary>旧実装互換用の CryptProtectData/CryptUnprotectData 経路。</summary>
    Private Function LegacyCryptTransform(input As Byte(), protect As Boolean) As Byte()
        Dim inBlob As New DataBlob With {
            .cbData = input.Length,
            .pbData = Marshal.AllocHGlobal(Math.Max(input.Length, 1))
        }
        Dim outBlob As New DataBlob()
        Dim entropy As New DataBlob()
        Try
            Marshal.Copy(input, 0, inBlob.pbData, input.Length)
            Dim ok As Boolean
            If protect Then
                ok = CryptProtectData(inBlob, "VRChat_Screenshot_Discord Webhook",
                                      entropy, IntPtr.Zero, IntPtr.Zero,
                                      CryptProtectUiForbidden, outBlob)
            Else
                Dim descr As IntPtr = IntPtr.Zero
                ok = CryptUnprotectData(inBlob, descr, entropy, IntPtr.Zero,
                                        IntPtr.Zero, CryptProtectUiForbidden, outBlob)
                If descr <> IntPtr.Zero Then LocalFree(descr)
            End If
            If Not ok Then
                Throw New CryptographicException(
                    "DPAPI " & If(protect, "CryptProtectData", "CryptUnprotectData") &
                    " failed (Win32 error " & Marshal.GetLastWin32Error() & ")")
            End If

            Dim result(outBlob.cbData - 1) As Byte
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData)
            Return result
        Finally
            If inBlob.pbData <> IntPtr.Zero Then Marshal.FreeHGlobal(inBlob.pbData)
            If outBlob.pbData <> IntPtr.Zero Then LocalFree(outBlob.pbData)
        End Try
    End Function

End Module

''' <summary>
''' 設定ファイル破損時の退避と原子的な保存。
''' JSON が壊れていて読み込めなかった場合、そのまま空として扱って次回保存で
''' 上書きすると、復旧できたはずの元データが消えてしまう。読み込み失敗時は
''' 元ファイルを「.corrupt-日時」へコピー退避してから空として扱う
''' (元ファイル自体は削除しない。退避コピーが残るので手で復旧できる)。
''' WebhookSecretProtector と同じファイルに置くのは、無料版/Pro版/各セルフ
''' テストの明示的な Compile 一覧すべてにこのファイルが含まれるため。
''' </summary>
Public Module SettingsFileGuard

    ''' <summary>破損ファイルを退避コピーし、退避先パスを返す。失敗時は空文字。</summary>
    Public Function BackupCorruptFile(filePath As String) As String
        Try
            If String.IsNullOrEmpty(filePath) OrElse Not File.Exists(filePath) Then
                Return String.Empty
            End If
            Dim stamp As String = DateTime.Now.ToString("yyyyMMddHHmmss")
            Dim backupPath As String = filePath & ".corrupt-" & stamp
            Dim suffix As Integer = 1
            While File.Exists(backupPath)
                suffix += 1
                backupPath = filePath & ".corrupt-" & stamp & "-" & suffix
            End While
            File.Copy(filePath, backupPath, overwrite:=False)
            Return backupPath
        Catch
            Return String.Empty
        End Try
    End Function

    ''' <summary>
    ''' 一時ファイルへ書いてから置換する原子的な保存。
    ''' 書き込み途中で電源が落ちても元のファイルが壊れない。
    ''' </summary>
    Public Sub WriteAllTextAtomic(filePath As String, contents As String)
        Dim folder As String = Path.GetDirectoryName(filePath)
        If Not String.IsNullOrEmpty(folder) Then Directory.CreateDirectory(folder)
        Dim tempPath As String = filePath & ".tmp"
        File.WriteAllText(tempPath, contents)
        If File.Exists(filePath) Then
            File.Replace(tempPath, filePath, Nothing)
        Else
            File.Move(tempPath, filePath)
        End If
    End Sub

End Module
