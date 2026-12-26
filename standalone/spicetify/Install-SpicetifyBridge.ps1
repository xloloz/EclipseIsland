$ErrorActionPreference='Stop'
$dir=Join-Path $env:LOCALAPPDATA 'EclipseIsland'
New-Item -ItemType Directory -Force $dir | Out-Null
$tokenPath=Join-Path $dir 'spotify-token.txt'
if (!(Test-Path $tokenPath)) {
  $bytes=New-Object byte[] 32
  $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
  try {$rng.GetBytes($bytes)} finally {$rng.Dispose()}
  [IO.File]::WriteAllText($tokenPath,[Convert]::ToBase64String($bytes))
}
$token=[IO.File]::ReadAllText($tokenPath).Trim()
$extensions=Join-Path $env:APPDATA 'spicetify/Extensions'
New-Item -ItemType Directory -Force $extensions | Out-Null
$js=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'eclipse-volume.js')).Replace('__ECLIPSE_TOKEN__',$token)
[IO.File]::WriteAllText((Join-Path $extensions 'eclipse-volume.js'),$js)
spicetify config extensions eclipse-volume.js
if ($LASTEXITCODE -ne 0) {throw 'Spicetify configuration failed'}
spicetify apply
if ($LASTEXITCODE -ne 0) {throw 'Spicetify apply failed'}
