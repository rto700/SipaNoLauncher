' Silver Palace quick start - launcher entry point (no console window).
' Shortcut arguments are forwarded to sp-worker.ps1, endfield-nolauncher style:
'   --game "D:\path\to\SilverPalaceLauncherCN.exe"   (same as -LauncherExe)
'   --launcher "...", --game=..., --launcher=...
' Anything else is passed through, e.g.: -GhostGraceSec 3  -GameProcess Foo-Win64-Shipping
Option Explicit

Dim fso, sh, here, ps1, cmd, i, a, args, lc
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("Shell.Application")
here = fso.GetParentFolderName(WScript.ScriptFullName)
ps1 = fso.BuildPath(here, "sp-worker.ps1")
If Not fso.FileExists(ps1) Then
    MsgBox "sp-worker.ps1 not found next to this script:" & vbCrLf & ps1, 16, "Silver Palace"
    WScript.Quit 1
End If

args = ""
i = 0
Do While i < WScript.Arguments.Count
    a = WScript.Arguments(i)
    lc = LCase(a)
    If lc = "--game" Or lc = "--launcher" Then
        i = i + 1
        If i < WScript.Arguments.Count Then args = args & " -LauncherExe " & Q(WScript.Arguments(i))
    ElseIf Left(lc, 7) = "--game=" Then
        args = args & " -LauncherExe " & Q(Mid(a, 8))
    ElseIf Left(lc, 11) = "--launcher=" Then
        args = args & " -LauncherExe " & Q(Mid(a, 12))
    Else
        args = args & " " & Q(a)
    End If
    i = i + 1
Loop

cmd = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & ps1 & """" & args
sh.ShellExecute "powershell.exe", cmd, here, "runas", 0

Function Q(s)
    If InStr(s, " ") > 0 Or InStr(s, vbTab) > 0 Then
        Q = """" & s & """"
    Else
        Q = s
    End If
End Function
