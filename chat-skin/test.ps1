# Runs the app against the fake chat window and checks reading, sending, hiding, clipboard and restore.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Text; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, int[] r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);
  public static void Click(IntPtr h, int x, int y){ var r=new int[4]; GetWindowRect(h,r); SetCursorPos(r[0]+x,r[1]+y); mouse_event(2,0,0,0,IntPtr.Zero); mouse_event(4,0,0,0,IntPtr.Zero); }
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  public static void Wheel(int d){ mouse_event(0x800,0,0,unchecked((uint)d),IntPtr.Zero); }
  public static void CtrlWheel(int d){ keybd_event(0x11,0,0,IntPtr.Zero); System.Threading.Thread.Sleep(100); Wheel(d); System.Threading.Thread.Sleep(200); keybd_event(0x11,0,2,IntPtr.Zero); }
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  public static int Left(string t){ var r=new int[4]; GetWindowRect(FindWindow("EVA_Window_Dblclk",t),r); return r[0]; }
}
'@
New-Item -ItemType Directory -Force out | Out-Null
$log = "$PWD\out\fake.txt"; Remove-Item $log -ErrorAction Ignore
Remove-Item "$env:APPDATA\ChatSkin" -Recurse -Force -ErrorAction Ignore
$fail = 0; $ErrorActionPreference = 'Continue'
function Check($name, $ok) { if ($ok) { "PASS $name" } else { "FAIL $name"; $script:fail++ } }
function Shot($n) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $i = New-Object Drawing.Bitmap $b.Width, $b.Height
  $g = [Drawing.Graphics]::FromImage($i); $g.CopyFromScreen(0, 0, 0, 0, $i.Size); $i.Save("$PWD\out\$n.jpg", [Drawing.Imaging.ImageFormat]::Jpeg); $g.Dispose(); $i.Dispose()
}
function Yellow {
  $i = New-Object Drawing.Bitmap 360, 580; $g = [Drawing.Graphics]::FromImage($i); $g.CopyFromScreen(300, 60, 0, 0, $i.Size); $n = 0
  for ($x = 5; $x -lt 360; $x += 10) { for ($y = 5; $y -lt 580; $y += 10) { $c = $i.GetPixel($x, $y); if ($c.R -gt 230 -and $c.G -gt 200 -and $c.B -lt 60) { $n++ } } }
  $g.Dispose(); $i.Dispose(); $n
}
function StartApp($exe) { Start-Process $exe; Start-Sleep 5; Get-Process ChatSkin -ErrorAction Ignore | Select-Object -First 1 }
$inst = "$env:LOCALAPPDATA\Programs\ChatSkin\ChatSkin.exe"
function Say($text) { [Windows.Forms.Clipboard]::SetText($text); [Windows.Forms.SendKeys]::SendWait('^v'); Start-Sleep -Milliseconds 300; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 5 }
# --- login screen ---
$fake = Start-Process FakeChat\bin\Release\net48\KakaoTalk.exe -ArgumentList "`"$log`"", 'login' -PassThru; Start-Sleep 2
Check 'login screen is yellow without the app' ((Yellow) -gt 500)
$fake.Kill(); Start-Sleep 1
$app = StartApp App\bin\Release\net48\ChatSkin.exe
Check 'runs from its permanent folder' ($app.Path -eq $inst)
$lnk = "$([Environment]::GetFolderPath('Desktop'))\Claude.lnk"
Check 'desktop shortcut works' ((Test-Path $lnk) -and (New-Object -ComObject WScript.Shell).CreateShortcut($lnk).TargetPath -eq $inst)
$fake = Start-Process FakeChat\bin\Release\net48\KakaoTalk.exe -ArgumentList "`"$log`"", 'login' -PassThru; Start-Sleep 3
$h = [W]::FindWindow('EVA_Window', '카카오톡'); [W]::SetForegroundWindow($h) | Out-Null
[W]::Click($h, 150, 302); Start-Sleep 1
[Windows.Forms.SendKeys]::SendWait('test1234'); Start-Sleep 1
Check 'no yellow is visible' ((Yellow) -eq 0)
Shot 9-login
[Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2
Check 'password reached the real box' ((Get-Content $log -Raw -Encoding UTF8) -match 'LOGIN test1234')
Shot 6-after-login
$fake.Kill(); Start-Sleep 1
$fake = Start-Process FakeChat\bin\Release\net48\KakaoTalk.exe -ArgumentList "`"$log`"", 'login' -PassThru; Start-Sleep 3
[W]::Click([W]::FindWindow('EVA_Window', '카카오톡'), 180, 552); Start-Sleep 1
Check 'the original screen can be shown' ((Yellow) -gt 300)
$fake.Kill(); $app.CloseMainWindow() | Out-Null; Start-Sleep 3
Check 'app closed after login' $app.HasExited
Remove-Item "$env:APPDATA\ChatSkin" -Recurse -Force -ErrorAction Ignore
# --- chat rooms ---
[Windows.Forms.Clipboard]::SetText('내가 복사해 둔 글')
$fake = Start-Process FakeChat\bin\Release\net48\KakaoTalk.exe -ArgumentList "`"$log`"" -PassThru
Start-Sleep 2; Shot 0-before
$app = StartApp $inst
Start-Sleep 2
function Log { Get-Content $log -Raw -Encoding UTF8 }
$m = $app.MainWindowHandle; $gone = [IntPtr]::Zero
Check 'app is running' (-not $app.HasExited)
Check 'open room moved off screen' ([W]::Left('동기 모임 (4)') -gt 1024)
Check 'only one room stays open' ([W]::FindWindow('EVA_Window_Dblclk', '지민') -eq $gone)
Check 'main window is tucked away' ([W]::Left('카카오톡') -gt 1024)
Check 'conversation was read' ((Log) -match 'COPIED')
Check 'clipboard was given back' ([Windows.Forms.Clipboard]::GetText() -eq '내가 복사해 둔 글')
Shot 1-group
[W]::SetForegroundWindow($m) | Out-Null; Start-Sleep 1
[W]::Click($m, 110, 133); Start-Sleep 1; Say '지민'; Start-Sleep 2
Check 'my name was learned' ((Get-Content "$env:APPDATA\ChatSkin\me.txt" -Raw -Encoding UTF8) -match '나령')
Say '응 7시 좋아!'; Start-Sleep 2
Check 'search opens a room, message sent once' (([regex]::Matches((Log), 'SENT ')).Count -eq 1 -and (Log) -match 'SENT 지민: 응 7시 좋아!')
Check 'the earlier room was closed' ([W]::FindWindow('EVA_Window_Dblclk', '동기 모임 (4)') -eq $gone)
Shot 2-sent
[Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; Say 'after-esc'
Check 'esc does nothing' ((Log) -match 'SENT 지민: after-esc')
[W]::Click($m, 110, 201); Start-Sleep 1; Say 'hello'; Shot 3-cover
Check 'nothing is sent from a made-up conversation' (-not ((Log) -match 'hello'))
[W]::Click($m, 110, 267); Start-Sleep 2; Say 'back'
Check 'its entry in the list leads back to the room' ((Log) -match 'SENT 지민: back')
[W]::Click($m, 40, 540); Start-Sleep 1; Shot 4-folded
Check 'the list folds' ((Get-Content "$env:APPDATA\ChatSkin\list.txt") -eq 'closed')
[W]::Click($m, 40, 649); Start-Sleep 1; Shot 5-unfolded
Check 'the list unfolds' ((Get-Content "$env:APPDATA\ChatSkin\list.txt") -eq 'open')
[W]::Click($m, 110, 600); Start-Sleep 3; Say 'to-group'
Check 'a row in the strip opens a room' ((Log) -match 'SENT 동기 모임 \(4\): to-group')
[W]::Click($m, 110, 100); Start-Sleep 1; Shot 6-new
[W]::Click($m, 110, 133); Start-Sleep 1; Say '지민'; Start-Sleep 2; Say 'to-search'
Check 'searching works from a new chat' ((Log) -match 'SENT 지민: to-search')
[W]::ShowWindow([W]::FindWindow('EVA_Window_Dblclk', '카카오톡'), 0) | Out-Null; Start-Sleep 2
[W]::Click($m, 110, 133); Start-Sleep -Milliseconds 300; Say '민서'; Start-Sleep 3; Say 'from-tray'
Check 'searching works while KakaoTalk is in the tray' ((Log) -match 'SENT 민서: from-tray')
Check 'real list stays hidden' ([W]::Left('카카오톡') -gt 1024)
Check 'nothing was sent twice' (([regex]::Matches((Log), 'SENT ')).Count -eq 6)
Shot 7-newroom
[W]::Click($app.MainWindowHandle, 700, 56); [W]::CtrlWheel(120); [W]::CtrlWheel(120); Start-Sleep 1
Check 'ctrl and wheel change the text size' ((Get-Content "$env:APPDATA\ChatSkin\zoom.txt") -eq '1.2')
Shot 8-zoom
Start-Process $inst; Start-Sleep 2
Check 'only one copy runs' (@(Get-Process ChatSkin).Count -eq 1)
[W]::ShowWindow([W]::FindWindow('EVA_Window_Dblclk', '카카오톡'), 0) | Out-Null; Start-Sleep 2 # closed to the tray
$app.CloseMainWindow() | Out-Null; Start-Sleep 3
Check 'app closed' $app.HasExited
Check 'main window is back' ([W]::Left('카카오톡') -eq 660)
Check 'real window is back' ([W]::Left('민서') -eq 200)
Shot 4-after
Get-ChildItem out\*.jpg | ForEach-Object { "IMG $($_.BaseName) $([Convert]::ToBase64String([IO.File]::ReadAllBytes($_.FullName)))" }
$fake.Kill(); Get-Content $log -Encoding UTF8
exit $fail
