# Runs the app against the fake chat window and checks reading, sending, hiding, clipboard and restore.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Text; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, int[] r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  public static int Left(string t){ var r=new int[4]; GetWindowRect(FindWindow("EVA_Window_Dblclk",t),r); return r[0]; }
}
'@
New-Item -ItemType Directory -Force out | Out-Null
$log = "$PWD\out\fake.txt"; Remove-Item $log -ErrorAction Ignore
Remove-Item "$env:APPDATA\ChatSkin" -Recurse -Force -ErrorAction Ignore
$fail = 0
function Check($name, $ok) { if ($ok) { "PASS $name" } else { "FAIL $name"; $script:fail++ } }
function Shot($n) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $i = New-Object Drawing.Bitmap $b.Width, $b.Height
  $g = [Drawing.Graphics]::FromImage($i); $g.CopyFromScreen(0, 0, 0, 0, $i.Size); $i.Save("$PWD\out\$n.png"); $g.Dispose(); $i.Dispose()
}
[Windows.Forms.Clipboard]::SetText('내가 복사해 둔 글')
$fake = Start-Process FakeChat\bin\Release\net48\KakaoTalk.exe -ArgumentList "`"$log`"" -PassThru
Start-Sleep 2; Shot 0-before
$app = Start-Process App\bin\Release\net48\ChatSkin.exe -PassThru
Start-Sleep 6
Check 'app is running' (-not $app.HasExited)
Check 'real window moved off screen' ([W]::Left('지민') -gt [Windows.Forms.Screen]::PrimaryScreen.Bounds.Width)
Check 'conversation was read' ((Get-Content $log -Raw -Encoding UTF8) -match 'COPIED')
Check 'clipboard was given back' ([Windows.Forms.Clipboard]::GetText() -eq '내가 복사해 둔 글')
Check 'my name was learned' ((Get-Content "$env:APPDATA\ChatSkin\me.txt" -Raw -Encoding UTF8) -match '나령')
Shot 1-chat
$app.Refresh(); [W]::SetForegroundWindow($app.MainWindowHandle) | Out-Null; Start-Sleep 1
[Windows.Forms.Clipboard]::SetText('응 7시 좋아!'); [Windows.Forms.SendKeys]::SendWait('^v'); Start-Sleep -Milliseconds 300
[Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 6
$t = Get-Content $log -Raw -Encoding UTF8
Check 'message was sent once' (([regex]::Matches($t, 'SENT ')).Count -eq 1 -and $t -match '응 7시 좋아!')
Shot 2-sent
[Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; Shot 3-cover
[Windows.Forms.SendKeys]::SendWait('hello{ENTER}'); Start-Sleep 2
Check 'nothing is sent while covered' (([regex]::Matches((Get-Content $log -Raw -Encoding UTF8), 'SENT ')).Count -eq 1)
$app.CloseMainWindow() | Out-Null; Start-Sleep 3
Check 'app closed' $app.HasExited
Check 'real window is back' ([W]::Left('지민') -eq 60)
Shot 4-after
$fake.Kill(); Get-Content $log -Encoding UTF8
exit $fail
