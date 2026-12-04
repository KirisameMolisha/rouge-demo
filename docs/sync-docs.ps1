# 同步权威文档到仓库 docs/
# 权威文件在仓库外（B:\Unity 根目录），本脚本把它们复制进来，供 GitHub 发布。
# 用法：在 Unity 里改完 GDD / 需求表后，右键本文件 -> 使用 PowerShell 运行，
#       或在终端执行： pwsh -File docs\sync-docs.ps1

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$sourceRoot = Split-Path -Parent $repoRoot   # B:\Unity
$dest = $PSScriptRoot

# 只同步对外发布的文档（版本记录属内部资料，不发布）
$files = @(
    'Rouge-GDD-v3.3.md',
    'Rouge-GDD-v3.3.docx',
    '10-功能需求跟踪表.xlsx'
)

Write-Host "源目录: $sourceRoot" -ForegroundColor Cyan
Write-Host "目标:   $dest" -ForegroundColor Cyan

foreach ($name in $files) {
    $src = Join-Path $sourceRoot $name
    if (-not (Test-Path $src)) {
        Write-Warning "跳过（源文件不存在）: $name"
        continue
    }
    Copy-Item $src (Join-Path $dest $name) -Force
    $item = Get-Item $src
    Write-Host ("  已同步 {0}  ({1:N1} KB, {2:MM-dd HH:mm})" -f $name, ($item.Length / 1KB), $item.LastWriteTime)
}

Write-Host "`n完成。记得 git add docs 并提交。" -ForegroundColor Green
