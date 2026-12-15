# Build Codex Account Relay (WebView2 UI + C# host). Requires Windows csc + WebView2 SDK dlls in .\lib
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ `
  /out:"$root\CodexAccountSwitcher.exe" `
  /win32icon:"$root\CodexAccountSwitcher.ico" `
  /win32manifest:"$root\app.manifest" `
  /resource:"$root\index.html",index.html `
  /reference:"$root\lib\Microsoft.Web.WebView2.Core.dll" `
  /reference:"$root\lib\Microsoft.Web.WebView2.WinForms.dll" `
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
  /reference:System.Web.Extensions.dll `
  "$root\Core.cs" "$root\Program.cs"
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
Copy-Item "$root\lib\Microsoft.Web.WebView2.Core.dll" $root -Force
Copy-Item "$root\lib\Microsoft.Web.WebView2.WinForms.dll" $root -Force
Copy-Item "$root\lib\WebView2Loader.dll" $root -Force
Write-Output 'BUILD_OK'
