# Build the framework-dependent single file with the runtime download prompt.
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if ($env:VSCMD_ARG_TGT_ARCH -ne 'x64') {
        $where = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        $vs = & $where -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        if (!$vs) { throw 'Install Visual Studio C++ x64 build tools and a Windows SDK.' }
        Push-Location (Join-Path $vs 'Common7\Tools')
        try { $vars = & $env:ComSpec /d /c '.\VsDevCmd.bat -no_logo -arch=x64 -host_arch=x64 && set' }
        finally { Pop-Location }
        if ($LASTEXITCODE) { throw 'Could not start the developer environment.' }
        foreach ($line in $vars) {
            if ($line -match '^(PATH|INCLUDE|LIB|LIBPATH)=(.*)$') {
                [Environment]::SetEnvironmentVariable($Matches[1], $Matches[2], 'Process')
            }
        }
    }
    $hostDir = Join-Path $PSScriptRoot 'artifacts\host'
    $out = Join-Path $PSScriptRoot 'artifacts\preview5'
    [void][IO.Directory]::CreateDirectory($hostDir)
    $sdk = (dotnet msbuild App/ScreenFamiliars.csproj -getProperty:BundledNETCoreAppPackageVersion,NetCoreRoot | ConvertFrom-Json).Properties
    $version = $sdk.BundledNETCoreAppPackageVersion
    $pack = Join-Path $sdk.NetCoreRoot "packs\Microsoft.NETCore.App.Host.win-x64\$version\runtimes\win-x64\native"
    dotnet run --project Icons -c Release --no-launch-profile -- "$hostDir\ScreenFamiliars.ico"
    if ($LASTEXITCODE) { throw 'Icon generation failed.' }
    rc.exe /nologo /i $hostDir /fo "$hostDir\host.res" Launcher\Host.rc
    if ($LASTEXITCODE) { throw 'Resource build failed.' }
    cl.exe /nologo /O2 /MT /EHsc /std:c++17 /DUNICODE /D_UNICODE /I $pack Launcher\Host.cpp "/Fo$hostDir\host.obj" "/Fe$hostDir\ScreenFamiliars.exe" /link /Brepro /SUBSYSTEM:WINDOWS /MANIFEST:EMBED /MANIFESTINPUT:app.manifest "$hostDir\host.res" user32.lib shell32.lib advapi32.lib
    if ($LASTEXITCODE) { throw 'Launcher compilation failed.' }
    dotnet publish App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true "-p:PreviewHost=$hostDir\ScreenFamiliars.exe" -o $out
    if ($LASTEXITCODE) { throw 'Publish failed.' }
    $exe = Join-Path $out 'ScreenFamiliars.exe'
    $empty = Join-Path $hostDir 'no-runtime'
    $partial = Join-Path $hostDir 'no-desktop'
    $fxr = "host\fxr\$version"
    [void][IO.Directory]::CreateDirectory($empty)
    [void][IO.Directory]::CreateDirectory("$partial\$fxr")
    Copy-Item -LiteralPath "$($sdk.NetCoreRoot)$fxr\hostfxr.dll" -Destination "$partial\$fxr" -Force
    foreach ($root in $empty, $partial, $sdk.NetCoreRoot) {
        $info = [Diagnostics.ProcessStartInfo]::new($exe, '--check-runtime')
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.Environment['DOTNET_ROOT_X64'] = $root
        $info.Environment['DOTNET_ROOT'] = $root
        $process = [Diagnostics.Process]::Start($info)
        if (!$process.WaitForExit(30000)) { throw 'Runtime check timed out.' }
        $expected = if ($root -eq $sdk.NetCoreRoot) { 0 } else { 10 }
        if ($process.ExitCode -ne $expected) { throw "Runtime check returned $($process.ExitCode) for $root" }
        $process.Dispose()
    }
    Get-FileHash -LiteralPath $exe
}
finally { Pop-Location }
