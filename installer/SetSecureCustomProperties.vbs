' SetSecureCustomProperties.vbs
'
' Visual Studio setup projects (.vdproj) cannot author arbitrary rows in
' the MSI Property table. This post-build script adds ADDSTARTUP to the
' SecureCustomProperties property of the built MSI so that a value given
' on the msiexec command line (e.g. /qn ADDSTARTUP=1) survives the
' client-to-server handoff of a managed/elevated (all-users) install and
' reaches the deferred custom action. Without it, Windows Installer may
' drop the public property and the custom action would see an empty
' value, silently taking the "leave startup unchanged" path.
'
' Usage: cscript.exe //nologo SetSecureCustomProperties.vbs <path-to-msi>
' Exit code 0 on success (including "already present"), 1 on failure so
' that the setup project build fails loudly instead of shipping an MSI
' without the property.

Option Explicit

Const msiOpenDatabaseModeTransact = 1
Const PropertyName = "SecureCustomProperties"
Const RequiredValue = "ADDSTARTUP"

Dim msiPath
If WScript.Arguments.Count < 1 Then
    WScript.Echo "Usage: SetSecureCustomProperties.vbs <path-to-msi>"
    WScript.Quit 1
End If
msiPath = WScript.Arguments(0)

Dim installer, database, view, record, existingValue, newValue
On Error Resume Next

Set installer = CreateObject("WindowsInstaller.Installer")
If Err.Number <> 0 Then Fail "cannot create WindowsInstaller.Installer: " & Err.Description

Set database = installer.OpenDatabase(msiPath, msiOpenDatabaseModeTransact)
If Err.Number <> 0 Then Fail "cannot open MSI database '" & msiPath & "': " & Err.Description

existingValue = ""
Set view = database.OpenView("SELECT `Value` FROM `Property` WHERE `Property` = '" & PropertyName & "'")
If Err.Number <> 0 Then Fail "cannot open Property view: " & Err.Description
view.Execute
If Err.Number <> 0 Then Fail "cannot query Property table: " & Err.Description
Set record = view.Fetch
If Not record Is Nothing Then existingValue = record.StringData(1)
view.Close

If ContainsToken(existingValue, RequiredValue) Then
    WScript.Echo PropertyName & " already contains " & RequiredValue & ": " & existingValue
    WScript.Quit 0
End If

If existingValue = "" Then
    newValue = RequiredValue
Else
    newValue = existingValue & ";" & RequiredValue
End If

If record Is Nothing Then
    Set view = database.OpenView("INSERT INTO `Property` (`Property`, `Value`) VALUES ('" & PropertyName & "', '" & newValue & "')")
    If Err.Number <> 0 Then Fail "cannot open insert view: " & Err.Description
    view.Execute
Else
    Set view = database.OpenView("UPDATE `Property` SET `Value` = ? WHERE `Property` = '" & PropertyName & "'")
    If Err.Number <> 0 Then Fail "cannot open update view: " & Err.Description
    Dim paramRecord
    Set paramRecord = installer.CreateRecord(1)
    paramRecord.StringData(1) = newValue
    view.Execute paramRecord
End If
If Err.Number <> 0 Then Fail "cannot write " & PropertyName & ": " & Err.Description
view.Close

database.Commit
If Err.Number <> 0 Then Fail "cannot commit MSI database: " & Err.Description

WScript.Echo PropertyName & " set to: " & newValue
WScript.Quit 0

Function ContainsToken(listValue, token)
    Dim parts, i
    ContainsToken = False
    If listValue = "" Then Exit Function
    parts = Split(listValue, ";")
    For i = 0 To UBound(parts)
        If StrComp(Trim(parts(i)), token, vbTextCompare) = 0 Then
            ContainsToken = True
            Exit Function
        End If
    Next
End Function

Sub Fail(message)
    WScript.Echo "ERROR: " & message
    WScript.Quit 1
End Sub
