$ErrorActionPreference = 'Stop'
$repoPath = Split-Path $PSScriptRoot -Parent
$testPath = Join-Path ([System.IO.Path]::GetTempPath()) ('moonphim-seo-dota-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testPath | Out-Null
try {
    # Reference already-built MovieWeb.dll + ASP.NET shared framework so tests run completely offline.
    $dllPath = Join-Path $repoPath 'bin\Release\net9.0\MovieWeb.dll'
    if (-not (Test-Path $dllPath)) {
        $dllPath = Join-Path $repoPath 'bin\Debug\net9.0\MovieWeb.dll'
    }
    if (-not (Test-Path $dllPath)) {
        throw "Build MovieWeb.csproj first (MovieWeb.dll not found)."
    }
    $escapedDll = [System.Security.SecurityElement]::Escape($dllPath)
    $binDir = Split-Path $dllPath -Parent
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net9.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
    <Reference Include="MovieWeb">
      <HintPath>$escapedDll</HintPath>
    </Reference>
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $testPath 'SeoDotATests.csproj') -Encoding UTF8
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'seo_dot_a_unit_check.cs.txt') -Destination (Join-Path $testPath 'Program.cs')
    dotnet build (Join-Path $testPath 'SeoDotATests.csproj') --verbosity quiet
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Copy-Item -Path (Join-Path $binDir '*.dll') -Destination (Join-Path $testPath 'bin\Debug\net9.0') -Force -ErrorAction SilentlyContinue
    dotnet (Join-Path $testPath 'bin\Debug\net9.0\SeoDotATests.dll')
    exit $LASTEXITCODE
}
finally {
    Remove-Item -LiteralPath $testPath -Recurse -Force -ErrorAction SilentlyContinue
}
