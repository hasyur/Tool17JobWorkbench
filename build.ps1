param(
    [string]$SdkRoot = (Join-Path $env:LOCALAPPDATA 'Temp\Tool17-WebView2-SDK-1.0.4314.35\package'),
    [string]$OutputDir = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$managedRoot = Join-Path $SdkRoot 'lib\net462'
$nativeLoader = Join-Path $SdkRoot 'runtimes\win-x64\native\WebView2Loader.dll'
$coreDll = Join-Path $managedRoot 'Microsoft.Web.WebView2.Core.dll'
$formsDll = Join-Path $managedRoot 'Microsoft.Web.WebView2.WinForms.dll'
$license = Join-Path $SdkRoot 'LICENSE.txt'
$exe = Join-Path $outputDir 'Tool17JobWorkbench.exe'
$webSource = Join-Path $projectRoot 'src\web'
$webAssets = @('index.html', 'styles.css', 'app.js') | ForEach-Object { Join-Path $webSource $_ }

foreach ($required in (@($compiler, $coreDll, $formsDll, $nativeLoader, (Join-Path $projectRoot 'src\BossCollector.js')) + $webAssets)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "Required build file is missing: $required" }
}

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
$sourceFiles = @(
    (Join-Path $projectRoot 'src\Program.cs'),
    (Join-Path $projectRoot 'src\Models.cs'),
    (Join-Path $projectRoot 'src\JobRules.cs'),
    (Join-Path $projectRoot 'src\WorkbenchStore.cs'),
    (Join-Path $projectRoot 'src\WorkbenchForm.cs'),
    (Join-Path $projectRoot 'src\LanWorkbenchServer.cs'),
    (Join-Path $projectRoot 'src\WorkbenchLan.cs'),
    (Join-Path $projectRoot 'src\WorkbenchSync.cs')
)
$arguments = @(
    '/nologo', '/langversion:5', '/target:winexe', '/platform:x64', "/out:$exe",
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Runtime.Serialization.dll',
    '/reference:System.Core.dll',
    "/reference:$coreDll",
    "/reference:$formsDll"
) + $sourceFiles

& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "C# build failed with exit code $LASTEXITCODE" }

Copy-Item -LiteralPath $coreDll -Destination $outputDir -Force
Copy-Item -LiteralPath $formsDll -Destination $outputDir -Force
Copy-Item -LiteralPath $nativeLoader -Destination $outputDir -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'src\BossCollector.js') -Destination $outputDir -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'Tool17JobWorkbench.exe.config') -Destination $outputDir -Force
$webOutput = Join-Path $outputDir 'web'
New-Item -ItemType Directory -Force -Path $webOutput | Out-Null
Copy-Item -LiteralPath $webAssets -Destination $webOutput -Force
if (Test-Path -LiteralPath $license -PathType Leaf) { Copy-Item -LiteralPath $license -Destination (Join-Path $outputDir 'WebView2-LICENSE.txt') -Force }
if (Test-Path -LiteralPath (Join-Path $projectRoot 'README.md') -PathType Leaf) { Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination $outputDir -Force }

Write-Host "Build complete: $exe"
Write-Host 'Copy the entire dist folder when moving the app to another computer.'
