param(
    [Parameter(Mandatory)] [string] $Vsix,
    [Parameter(Mandatory)] [string] $Out,
    [string[]] $Scenarios = @('grouping', 'switching', 'new-close', 'reorder', 'drag', 'theme'),
    [string] $Root = (Join-Path ([IO.Path]::GetTempPath()) 'vscode-tabs-demos'),
    [switch] $CleanDesktop
)

$ErrorActionPreference = 'Stop'
$Vsix = (Resolve-Path $Vsix).Path
New-Item -ItemType Directory -Force $Out, $Root | Out-Null
$Out = (Resolve-Path $Out).Path
$code = Join-Path $Root 'vscode'
$acme = Join-Path $Root 'acme'
$window = @{ X = 64; Y = 64; Width = 1280; Height = 800 }
$capture = @{ X = 24; Y = 24; Width = 1360; Height = 880 }
$fullScreen = @{ X = 0; Y = 0; Width = 1920; Height = 1080 }
$fullScreenScenarios = @('drag')
$started = [Diagnostics.Stopwatch]::StartNew()

function Log($message) {
    $line = '[{0,6:0.0}s] {1}' -f $started.Elapsed.TotalSeconds, $message
    Write-Host $line
    Add-Content (Join-Path $Out 'log.txt') $line
}

function Install-Code {
    if (Test-Path (Join-Path $code 'Code.exe')) { return }
    $zip = Join-Path $Root 'vscode.zip'
    Invoke-WebRequest 'https://update.code.visualstudio.com/latest/win32-x64-archive/stable' -OutFile $zip
    Expand-Archive $zip $code
    New-Item -ItemType Directory -Force (Join-Path $code 'data\user-data\User') | Out-Null
    $settings = [ordered]@{
        'window.commandCenter'                          = $false
        'window.menuBarVisibility'                      = 'compact'
        'window.title'                                  = '${dirty}${activeEditorShort}${separator}${rootPath}'
        'terminal.integrated.commandsToSkipShell'       = @('vscodeTabs.nextTab', 'vscodeTabs.previousTab')
        'window.titleBarStyle'                          = 'custom'
        'window.openFoldersInNewWindow'                 = 'on'
        'window.restoreWindows'                         = 'none'
        'workbench.colorTheme'                          = 'Default Dark Modern'
        'workbench.startupEditor'                       = 'none'
        'workbench.tips.enabled'                        = $false
        'workbench.secondarySideBar.defaultVisibility'  = 'hidden'
        'security.workspace.trust.enabled'              = $false
        'telemetry.telemetryLevel'                      = 'off'
        'update.mode'                                   = 'none'
        'update.showReleaseNotes'                       = $false
        'extensions.autoUpdate'                         = $false
        'extensions.autoCheckUpdates'                   = $false
        'extensions.ignoreRecommendations'              = $true
        'chat.disableAIFeatures'                        = $true
        'git.openRepositoryInParentFolders'             = 'never'
        'editor.minimap.enabled'                        = $false
    }
    $settings | ConvertTo-Json | Set-Content (Join-Path $code 'data\user-data\User\settings.json')
}

function New-Workspace {
    $files = @{
        'storefront\src\App.tsx'    = "import { useState } from `"react`";`nimport { Cart } from `"./components/Cart`";`n`nexport function App() {`n  const [items, setItems] = useState<string[]>([]);`n  return <Cart items={items} onAdd={(item) => setItems([...items, item])} />;`n}`n"
        'storefront\package.json'   = "{ `"name`": `"storefront`", `"private`": true }`n"
        'billing-api\src\invoice.ts' = "export interface Invoice {`n  id: string;`n  total: number;`n}`n`nexport const totalOf = (invoices: Invoice[]) =>`n  invoices.reduce((sum, invoice) => sum + invoice.total, 0);`n"
        'docs\README.md'            = "# Acme docs`n`nHow the storefront, billing and infra fit together.`n"
        'infra\main.tf'             = "resource `"azurerm_resource_group`" `"acme`" {`n  name     = `"acme`"`n  location = `"westeurope`"`n}`n"
    }
    foreach ($file in $files.Keys) {
        $path = Join-Path $acme $file
        New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
        Set-Content $path $files[$file] -NoNewline
    }
}

function Code-Windows { [Desktop]::Windows('Code') | Where-Object { $_.Visible -and $_.Class -eq 'Chrome_WidgetWin_1' -and $_.Title } }

function Wait-For([scriptblock] $condition, [string] $what, [int] $seconds = 60) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $result = & $condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 250
    }
    Save-Screen "timeout-$($what -replace '\W', '-')"
    throw "Timed out waiting for $what"
}

function Wait-Window([string] $folder) {
    Wait-For { Code-Windows | Where-Object { $_.Title -like "*$folder*" } | Select-Object -First 1 } "window $folder"
}

function Open-Folder([string] $folder, [string] $file) {
    $arguments = @('--disable-gpu', (Join-Path $acme $folder))
    if ($file) { $arguments += @('--goto', (Join-Path $acme "$folder\$file")) }
    Start-Process (Join-Path $code 'bin\code.cmd') -ArgumentList $arguments -WindowStyle Hidden
    $opened = Wait-Window $folder
    Log "opened $folder"
    $opened
}

function Save-Screen([string] $name) {
    & ffmpeg -loglevel error -y -f gdigrab -i desktop -frames:v 1 (Join-Path $Out "$name.png")
}

function Write-Windows([string] $label) {
    Log "windows $label"
    foreach ($process in 'Code', 'vscode-tabs') {
        foreach ($entry in [Desktop]::Windows($process) | Where-Object Visible) { Log "  $process $entry" }
    }
    foreach ($entry in [Desktop]::ChildWindows('vscode-tabs') | Where-Object Visible) { Log "  strip $entry" }
}

$script:recorder = $null
function Start-Recording([string] $name) {
    $area = if ($name -in $fullScreenScenarios) { $fullScreen } else { $capture }
    $info = [Diagnostics.ProcessStartInfo]::new('ffmpeg')
    foreach ($argument in @('-loglevel', 'error', '-y', '-f', 'gdigrab', '-framerate', '30',
            '-offset_x', $area.X, '-offset_y', $area.Y, '-video_size', "$($area.Width)x$($area.Height)",
            '-i', 'desktop', '-c:v', 'libx264', '-preset', 'ultrafast', '-pix_fmt', 'yuv420p',
            (Join-Path $Out "$name.mp4"))) { $info.ArgumentList.Add([string] $argument) }
    $info.RedirectStandardInput = $true
    $info.UseShellExecute = $false
    $script:recorder = [Diagnostics.Process]::Start($info)
    Start-Sleep -Milliseconds 800
    Log "recording $name"
}

function Stop-Recording([string] $name) {
    Start-Sleep -Milliseconds 800
    $script:recorder.StandardInput.Write('q')
    $script:recorder.StandardInput.Close()
    if (-not $script:recorder.WaitForExit(30000)) { $script:recorder.Kill() }
    $mp4 = Join-Path $Out "$name.mp4"
    & ffmpeg -loglevel error -y -i $mp4 -vf 'fps=15,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=none' (Join-Path $Out "$name.gif")
    Log "saved $name"
}

function Focus-Window($entry) {
    if (-not [Desktop]::Focus($entry.Handle)) { Log "focus failed, foreground is '$([Desktop]::Foreground())'" }
}

function Get-Strips { [Desktop]::ChildWindows('vscode-tabs') | Where-Object { $_.Visible -and $_.Bounds.Top -lt 1080 } }

function Get-Strip { Get-Strips | Sort-Object { $_.Bounds.Left } | Select-Object -First 1 }

function Get-Tabs($strip) {
    $bounds = $strip.Bounds
    $y = [int](($bounds.Top + $bounds.Bottom) / 2)
    $iconSlot = [int][Math]::Round(35 * $strip.Dpi / 96)
    $tabs = @([Desktop]::Segments($bounds.Left, $bounds.Right, $y, $iconSlot))
    $result = [pscustomobject]@{
        Y    = $y
        Tabs = @($tabs | Select-Object -SkipLast 1)
        Plus = $tabs[-1]
    }
    Log "tabs $(($result.Tabs | ForEach-Object { "$($_[0])-$($_[1])" }) -join ' ') plus $($result.Plus[0])-$($result.Plus[1])"
    $result
}

function Center($segment) { [int](($segment[0] + $segment[1]) / 2) }

function Wait-Strip {
    Wait-For {
        $strip = Get-Strip
        if ($strip -and $strip.Bounds.Left -eq $script:homeStrip.Left -and $strip.Bounds.Right -eq $script:homeStrip.Right) { $strip }
    } 'strip back in place'
}

$keys = @{ Ctrl = 0x11; Shift = 0x10; Tab = 0x09; K = 0x4B; T = 0x54; Down = 0x28; Escape = 0x1B; Enter = 0x0D; Backtick = 0xC0 }

$steps = @{
    grouping  = {
        $storefront = Code-Windows | Where-Object Title -like '*storefront*' | Select-Object -First 1
        Focus-Window $storefront
        Start-Sleep 1
        [Desktop]::Press($keys.Ctrl, $keys.Backtick)
        Start-Sleep 4
        [Desktop]::Type('code ..\billing-api')
        Start-Sleep -Milliseconds 600
        [Desktop]::Press($keys.Enter)
        Wait-Window 'billing-api' | Out-Null
        Start-Sleep 4
        Focus-Window (Code-Windows | Where-Object Title -like '*storefront*' | Select-Object -First 1)
        [Desktop]::Press($keys.Ctrl, $keys.Backtick)
        Start-Sleep 2
    }
    switching = {
        Focus-Window (Code-Windows | Select-Object -First 1)
        Start-Sleep 1
        foreach ($i in 1..3) { [Desktop]::Press($keys.Ctrl, $keys.Tab); Start-Sleep -Milliseconds 1400 }
        foreach ($i in 1..3) { [Desktop]::Press($keys.Ctrl, $keys.Shift, $keys.Tab); Start-Sleep -Milliseconds 1400 }
    }
    'new-close' = {
        $before = @(Code-Windows).Count
        $strip = Get-Tabs (Get-Strip)
        Start-Sleep 1
        [Desktop]::Click((Center $strip.Plus), $strip.Y)
        Wait-For { @(Code-Windows).Count -gt $before } 'new window' | Out-Null
        Start-Sleep 2
        Wait-Strip | Out-Null
        Start-Sleep 2
        $strip = Get-Tabs (Wait-Strip)
        [Desktop]::MoveTo($strip.Tabs[-1][1] - 30, $strip.Y)
        Start-Sleep 1
        [Desktop]::Click($strip.Tabs[-1][1] - 11, $strip.Y)
        Wait-For { @(Code-Windows).Count -eq $before } 'closed window' | Out-Null
        Start-Sleep 2
    }
    reorder     = {
        $strip = Get-Tabs (Get-Strip)
        Start-Sleep 1
        [Desktop]::Drag((Center $strip.Tabs[1]), $strip.Y, $strip.Tabs[0][0] + 10, $strip.Y)
        Start-Sleep 2
        $strip = Get-Tabs (Get-Strip)
        [Desktop]::Drag((Center $strip.Tabs[0]), $strip.Y, $strip.Tabs[-1][1] - 10, $strip.Y)
        Start-Sleep 2
    }
    drag        = {
        $strip = Get-Tabs (Get-Strip)
        Start-Sleep 1
        $from = Center $strip.Tabs[-1]
        [Desktop]::Drag($from, $strip.Y, $from + 200, $strip.Y + 420, 1400)
        Wait-For { @(Get-Strips).Count -ge 2 } 'second strip' | Out-Null
        Start-Sleep 3
        $main = Get-Strip
        $other = Get-Strips | Where-Object { $_.Handle -ne $main.Handle } | Select-Object -First 1
        $mainTabs = Get-Tabs $main
        $otherTabs = Get-Tabs $other
        [Desktop]::Drag((Center $otherTabs.Tabs[0]), $otherTabs.Y, $mainTabs.Tabs[-1][1] - 10, $mainTabs.Y, 1400)
        Wait-For { @(Get-Strips).Count -eq 1 } 'strips merged' | Out-Null
        Start-Sleep 2
    }
    theme       = {
        Focus-Window (Code-Windows | Select-Object -First 1)
        Start-Sleep 1
        [Desktop]::Press($keys.Ctrl, $keys.K)
        [Desktop]::Press($keys.Ctrl, $keys.T)
        Start-Sleep 2
        foreach ($i in 1..5) { [Desktop]::Press($keys.Down); Start-Sleep -Milliseconds 1300 }
        [Desktop]::Press($keys.Escape)
        Start-Sleep 2
    }
}

Add-Type -Path (Join-Path $PSScriptRoot 'Desktop.cs')
[Desktop]::Init()
if ($CleanDesktop) {
    (New-Object -ComObject Shell.Application).MinimizeAll()
    [Desktop]::PlainDesktop(0x30, 0x34, 0x3C)
}
Install-Code
New-Workspace
$env:PATH = "$(Join-Path $code 'bin');$env:PATH"
& (Join-Path $code 'bin\code.cmd') --install-extension $Vsix --force
Log "VS Code $((& (Join-Path $code 'bin\code.cmd') --version | Select-Object -First 1)), extension $(Split-Path $Vsix -Leaf), image $env:ImageVersion"

$first = Open-Folder 'storefront' 'src\App.tsx'
[Desktop]::Place($first.Handle, $window.X, $window.Y, $window.Width, $window.Height)
Wait-For { Get-Process vscode-tabs -ErrorAction SilentlyContinue } 'helper' | Out-Null
Log 'helper running'
Start-Sleep 3
Open-Folder 'docs' 'README.md' | Out-Null
Start-Sleep 3
Open-Folder 'infra' 'main.tf' | Out-Null
Start-Sleep 5
$script:homeStrip = (Get-Strip).Bounds
Write-Windows 'after setup'
Save-Screen 'setup'

foreach ($name in $Scenarios) {
    Start-Recording $name
    try { & $steps[$name] }
    finally {
        Stop-Recording $name
        Write-Windows "after $name"
        Save-Screen "after-$name"
    }
}
Log 'done'
