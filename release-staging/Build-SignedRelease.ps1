param([Parameter(Mandatory=$true)][string]$InstallerZip,[switch]$CreateNewKey,[string]$PrivateKeyPath=(Join-Path $env:LOCALAPPDATA 'EclipseIslandPublisher\private-key.xml'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$inputZip=(Resolve-Path -LiteralPath $InstallerZip).Path
$outDir=Split-Path -Parent $inputZip
$stage=Join-Path ([IO.Path]::GetTempPath()) ('EclipsePublish-'+[Guid]::NewGuid().ToString('N'))
$rsa=New-Object System.Security.Cryptography.RSACryptoServiceProvider -ArgumentList 3072
$rsa.PersistKeyInCsp=$false
$utf8=New-Object System.Text.UTF8Encoding -ArgumentList $false
try {
 if(Test-Path -LiteralPath $PrivateKeyPath){if($CreateNewKey){throw 'Key already exists; refusing to replace it.'};$rsa.FromXmlString([IO.File]::ReadAllText($PrivateKeyPath))}
 elseif($CreateNewKey){[void](New-Item -ItemType Directory -Force -Path (Split-Path -Parent $PrivateKeyPath));[IO.File]::WriteAllText($PrivateKeyPath,$rsa.ToXmlString($true),$utf8)}
 else{throw 'Private key not found.'}
 $payloadDir=Join-Path $stage 'payload';$bundleDir=Join-Path $stage 'bundle'
 [void](New-Item -ItemType Directory -Path $payloadDir,$bundleDir -Force)
 [IO.Compression.ZipFile]::ExtractToDirectory($inputZip,$payloadDir)
 $installer=Join-Path $payloadDir 'FixVolumeAndColors.ps1'
 $match=[regex]::Match([IO.File]::ReadAllText($installer),'(?im)^\$release\s*=\s*\[version\]\s*''(\d+\.\d+\.\d+)''\s*$')
 if(-not $match.Success){throw 'Installer version missing.'};$version=$match.Groups[1].Value
 $public=$rsa.ToXmlString($false)
 [IO.File]::WriteAllText((Join-Path $payloadDir 'UpdatePublicKey.xml'),$public,$utf8)
 $probe=[IO.File]::ReadAllBytes((Join-Path $payloadDir 'UpdateProbe.txt'))
 $oid=[Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256')
 [IO.File]::WriteAllText((Join-Path $payloadDir 'UpdateProbe.sig'),[Convert]::ToBase64String($rsa.SignData($probe,$oid)),$utf8)
 $name='EclipseIsland-V'+$version+'.zip';$payload=Join-Path $bundleDir $name
 [IO.Compression.ZipFile]::CreateFromDirectory($payloadDir,$payload)
 $manifest=[ordered]@{format='eclipse-update-v1';version=$version;filename=$name;size=(Get-Item -LiteralPath $payload).Length;sha256=(Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash.ToLowerInvariant()}
 $bytes=$utf8.GetBytes(($manifest | ConvertTo-Json -Compress))
 [IO.File]::WriteAllBytes((Join-Path $bundleDir 'manifest.json'),$bytes)
 [IO.File]::WriteAllText((Join-Path $bundleDir 'manifest.sig'),[Convert]::ToBase64String($rsa.SignData($bytes,$oid)),$utf8)
 $manual=Join-Path $outDir ('EclipseIsland-V'+$version+'-Trusted.zip');$bundle=Join-Path $outDir ('EclipseIsland-Update-'+$version+'.zip')
 if((Test-Path $manual) -or (Test-Path $bundle)){throw 'Output exists; move existing output files first.'}
 Copy-Item -LiteralPath $payload -Destination $manual
 [IO.Compression.ZipFile]::CreateFromDirectory($bundleDir,$bundle)
}finally{$rsa.Dispose();if(Test-Path -LiteralPath $stage){Remove-Item -LiteralPath $stage -Recurse -Force}}
