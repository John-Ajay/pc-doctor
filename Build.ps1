param([string]$Destination = (Join-Path $PSScriptRoot 'PCDoctor.exe'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework 4.x C# compiler is required.'
}
$arguments = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Management.dll',
    '/r:System.Xml.Linq.dll', '/r:Microsoft.CSharp.dll', "/out:$Destination",
    ('/win32manifest:' + (Join-Path $PSScriptRoot 'PcDoctor.manifest')),
    (Join-Path $PSScriptRoot 'PcDoctor.cs'),
    (Join-Path $PSScriptRoot 'Diagnostics.cs'),
    (Join-Path $PSScriptRoot 'PhonePopup.cs')
)
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
