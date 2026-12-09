$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw "C# compiler not found: $compiler" }
$testDir = Join-Path $PSScriptRoot ('bin\Tool17-CoreRules-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testDir -Force | Out-Null
$temporaryExe = Join-Path $testDir 'CoreRulesTests.exe'
$sourceFiles = @(
    (Join-Path $projectRoot 'src\Models.cs'),
    (Join-Path $projectRoot 'src\JobRules.cs'),
    (Join-Path $projectRoot 'src\WorkbenchStore.cs'),
    (Join-Path $PSScriptRoot 'CoreRulesTests.cs')
)
try {
    & $compiler /nologo /langversion:5 /target:exe "/out:$temporaryExe" /reference:System.Runtime.Serialization.dll @sourceFiles
    if ($LASTEXITCODE -ne 0) { throw "Core test build failed with exit code $LASTEXITCODE" }
    & $temporaryExe
    if ($LASTEXITCODE -ne 0) { throw "Core tests failed with exit code $LASTEXITCODE" }
}
finally {
    if (Test-Path -LiteralPath $temporaryExe -PathType Leaf) { Remove-Item -LiteralPath $temporaryExe -Force }
    if (!(Get-ChildItem -LiteralPath $testDir -Force | Select-Object -First 1)) {
        Remove-Item -LiteralPath $testDir
    }
}
