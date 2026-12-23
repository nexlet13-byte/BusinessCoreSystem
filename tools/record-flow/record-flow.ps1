<#
.SYNOPSIS
  README に載せる「受注 → 出荷・売上 → 請求締め → 入金 → 売掛金残高」の操作の GIF（docs/images/flow.gif）を作り直す。

.DESCRIPTION
  1. ブラウザテスト（tests/BusinessCore.BrowserTests/FlowRecordingTests.cs）を、環境変数 RECORD_FLOW_DIR を付けて動かす。
     アプリを一時のデータベースで起動し、実際の画面を操作して WebM に録画する。
  2. ffmpeg で WebM を GIF にする（色を絞り、幅 800px・6 コマ/秒にして、README が重くならない大きさにする）。

  必要なもの：.NET SDK、ffmpeg（winget install --id Gyan.FFmpeg -e）、SQL Server
  （環境変数 BUSINESSCORE_TEST_CONNECTION があればその SQL Server、なければ Docker のコンテナ。例：Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True）。
  ブラウザは、環境変数 BROWSER_CHANNEL（例：msedge）があればそれを使う。

.EXAMPLE
  $env:BUSINESSCORE_TEST_CONNECTION = 'Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True'
  $env:BROWSER_CHANNEL = 'msedge'
  ./tools/record-flow/record-flow.ps1
#>
[CmdletBinding()]
param(
    # 出力する GIF。
    [string]$Output = (Join-Path $PSScriptRoot '../../docs/images/flow.gif'),
    # GIF の幅（ピクセル）。
    [int]$Width = 800,
    # 1 秒あたりのコマ数。
    [int]$Fps = 6
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '../..')
$work = Join-Path ([System.IO.Path]::GetTempPath()) "record-flow-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $work | Out-Null

try {
    $env:RECORD_FLOW_DIR = $work
    $env:SkipDashboardBuild = 'true'
    dotnet test (Join-Path $repo 'tests/BusinessCore.BrowserTests') --filter 'FullyQualifiedName~FlowRecording'
    if ($LASTEXITCODE -ne 0) { throw '録画のテストが失敗しました。' }

    $webm = Join-Path $work 'flow.webm'
    if (-not (Test-Path $webm)) { throw "録画の WebM ができていません: $webm" }

    $filter = "fps=$Fps,scale=${Width}:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=96:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle"
    $out = [System.IO.Path]::GetFullPath($Output)
    ffmpeg -y -loglevel error -i $webm -vf $filter -loop 0 $out
    if ($LASTEXITCODE -ne 0) { throw 'ffmpeg での GIF への変換に失敗しました。' }

    $size = [math]::Round((Get-Item $out).Length / 1MB, 1)
    Write-Host "作成しました: $out（$size MB）"
    if ($size -gt 5) { Write-Warning 'GIF が 5 MB を超えています。-Width や -Fps を下げてください。' }
}
finally {
    Remove-Item Env:RECORD_FLOW_DIR -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
