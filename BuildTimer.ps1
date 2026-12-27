$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item Bin -ItemType Directory -Force | Out-Null
$packages = @{
 'naudio.core' = '794645DBFD30E4880663D52D9D9224D55C301FA54228FF623C95D572C7887347'
 'naudio.wasapi' = 'C8396B8DBAB86A2619EDFD9158BEAF18C21CB86677099B5594950FD8651B9D1A'
}
foreach ($n in $packages.Keys) {
    $zip = "Bin/$n.zip"
    if (!(Test-Path $zip)) {
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$n/2.2.1/$n.2.2.1.nupkg" -OutFile $zip -UseBasicParsing
    }
    if ((Get-FileHash $zip).Hash -ne $packages[$n]) { throw "Invalid package: $n" }
    Expand-Archive $zip "Bin/$n" -Force
    Copy-Item "Bin/$n/lib/netstandard2.0/$n.dll" Bin -Force
}
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
& "$fx\csc.exe" /nologo /target:winexe /win32icon:Main.ico /out:Bin\SoundKeeperTimer.exe "/r:$fx\netstandard.dll" /r:Bin\NAudio.Core.dll /r:Bin\NAudio.Wasapi.dll Timer.cs
if ($LASTEXITCODE) { throw 'Build failed' }
