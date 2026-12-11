<#
.SYNOPSIS
  Builds and runs the WinForge test suites with the C# compiler that ships with Windows.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1
  Unit + UI checks. Safe on any PC: demo data and a throwaway HKCU\Software\WinForgeTest key only.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1 -Mode sandbox
  Destructive end-to-end run inside Windows Sandbox (applies and reverts every tweak, installs apps, ...).
  Optional -Groups "tweaks,cli" re-runs selected groups only.
  -Iso <Windows 11 ISO> maps its folder read-only for the MicroWin end-to-end build (group "microwin").
#>
param(
  [ValidateSet('all', 'unit', 'ui', 'shots', 'sandbox')][string]$Mode = 'all',
  [string]$Groups = '',
  [string]$Iso = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$bin = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force $bin | Out-Null

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe (.NET Framework 4.x) not found.' }

$sources = 'Localization.cs', 'CoreInfra.cs', 'TweaksEngine.cs', 'WingetApps.cs', 'DebloatAndDnsEngine.cs', 'UpdatesAndRepair.cs', 'AdvancedEngine.cs', 'MicroWinEngine.cs', 'Program.cs' |
  ForEach-Object { Join-Path $root $_ }
$refs = '/reference:System.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll', '/reference:System.ServiceProcess.dll', '/reference:System.Management.dll', '/reference:System.Xml.dll'
$icon = @()
if (Test-Path (Join-Path $root 'app.ico')) { $icon = @('/win32icon:' + (Join-Path $root 'app.ico')) }

function Invoke-Csc([string]$Target, [string]$Out, [string[]]$Files, [string[]]$Extra) {
  & $csc /nologo $Target /optimize+ /platform:anycpu /codepage:65001 /utf8output /warn:4 ('/win32manifest:' + (Join-Path $root 'app.manifest')) @icon @refs @Extra ('/out:' + $Out) @Files
  if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $Out" }
}

$tests = Join-Path $bin 'WinForgeTests.exe'
Write-Host 'Building the test runner...'
Invoke-Csc '/target:exe' $tests ($sources + (Join-Path $PSScriptRoot 'WinForgeTests.cs') + (Join-Path $PSScriptRoot 'IntegrationTests.cs') + (Join-Path $PSScriptRoot 'MicroWinTests.cs')) @('/main:WinForge.Tests.TestMain')

if ($Mode -ne 'sandbox') {
  & $tests $Mode (Join-Path $bin "results-$Mode")
  exit $LASTEXITCODE
}

# ---------------------------------------------------------------- Windows Sandbox end-to-end run
$sandboxExe = Join-Path $env:WINDIR 'System32\WindowsSandbox.exe'
if (-not (Test-Path $sandboxExe)) { throw 'Windows Sandbox is not enabled (Windows Features > Windows Sandbox, then restart Windows).' }
if (Get-Process -Name WindowsSandbox, WindowsSandboxClient -ErrorAction SilentlyContinue) { throw 'Windows Sandbox is already running; close it first.' }

$gui = Join-Path $bin 'WinForge.exe'
Write-Host 'Building WinForge.exe for the command-line tests...'
Invoke-Csc '/target:winexe' $gui $sources @()

$sb = Join-Path $bin 'sandbox'
$in = Join-Path $sb 'in'
$out = Join-Path $sb 'out'
if (Test-Path $sb) { Remove-Item $sb -Recurse -Force }
New-Item -ItemType Directory -Force $in, $out | Out-Null
Copy-Item $tests, $gui $in
if ($Groups) { Set-Content -Path (Join-Path $in 'groups.txt') -Value $Groups -Encoding ASCII }
$isoMap = ''
if ($Iso) {
  if (-not (Test-Path $Iso)) { throw "ISO not found: $Iso" }
  $isoDir = Split-Path -Parent (Resolve-Path $Iso)
  Set-Content -Path (Join-Path $in 'iso.txt') -Value (Split-Path -Leaf $Iso) -Encoding UTF8
  $isoMap = "<MappedFolder><HostFolder>$isoDir</HostFolder><SandboxFolder>C:\wf\iso</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>"
}

@'
$ErrorActionPreference = 'Continue'
$out = 'C:\wf\out\int'
New-Item -ItemType Directory -Force $out | Out-Null
$local = 'C:\wft'
New-Item -ItemType Directory -Force $local | Out-Null
Copy-Item 'C:\wf\in\WinForgeTests.exe', 'C:\wf\in\WinForge.exe' $local -Force
$groups = ''
if (Test-Path 'C:\wf\in\groups.txt') { $groups = (Get-Content 'C:\wf\in\groups.txt' -Raw).Trim() }
"start $(Get-Date -Format o) groups='$groups'" | Out-File "$out\runner.txt" -Encoding UTF8
$argList = @('integration', $out, "$local\WinForge.exe")
if ($groups) { $argList += $groups }
$p = Start-Process -FilePath "$local\WinForgeTests.exe" -ArgumentList $argList -PassThru -Wait -NoNewWindow
"exit=$($p.ExitCode) end $(Get-Date -Format o)" | Out-File "$out\runner.txt" -Append -Encoding UTF8
Copy-Item "$env:APPDATA\WinForge\logs\*" $out -ErrorAction SilentlyContinue
'DONE' | Out-File "$out\done.txt" -Encoding UTF8
shutdown /s /t 20
'@ | Set-Content -Path (Join-Path $in 'integration.ps1') -Encoding UTF8

$wsb = Join-Path $sb 'integration.wsb'
@"
<Configuration>
  <MappedFolders>
    <MappedFolder><HostFolder>$in</HostFolder><SandboxFolder>C:\wf\in</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$out</HostFolder><SandboxFolder>C:\wf\out</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
    $isoMap
  </MappedFolders>
  <LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\wf\in\integration.ps1</Command></LogonCommand>
  <MemoryInMB>8192</MemoryInMB>
</Configuration>
"@ | Set-Content -Path $wsb -Encoding UTF8

Start-Process -FilePath $sandboxExe -ArgumentList ('"' + $wsb + '"')
$results = Join-Path $out 'int\results-integration.txt'
Write-Host "Windows Sandbox started. Live results: $results"
Write-Host 'The run takes about an hour; the sandbox shuts itself down when it is finished.'
$done = Join-Path $out 'int\done.txt'
while (-not (Test-Path $done)) { Start-Sleep -Seconds 20 }
Get-Content $results | Select-String -Pattern 'FAIL|RESULT' | ForEach-Object { $_.Line }
$runner = Get-Content (Join-Path $out 'int\runner.txt') -Raw
if ($runner -match 'exit=0') { exit 0 } else { exit 1 }
