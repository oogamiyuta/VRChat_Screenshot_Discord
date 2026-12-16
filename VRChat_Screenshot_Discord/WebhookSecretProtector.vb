Imports System.Runtime.InteropServices
Imports System.Security.Cryptography
Imports System.Text

''' <summary>
''' Webhook URL を Windows DPAPI (CryptProtectData, 現在のユーザー範囲) で
''' 暗号化して保存するためのヘルパー (decision25)。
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
