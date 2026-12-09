Set-Location $PSScriptRoot
$out = "PROJECT_CODE.txt"
"PROGRESS NOTES" | Out-File $out -Encoding utf8
if (Test-Path PROGRESS.md) { Get-Content PROGRESS.md | Out-File $out -Append -Encoding utf8 }
Get-ChildItem Assets -Recurse -Include *.cs,*.shader | ForEach-Object {
  "`n===== FILE: $($_.FullName.Replace((Get-Location).Path + '\','')) =====`n" | Out-File $out -Append -Encoding utf8
  Get-Content $_.FullName | Out-File $out -Append -Encoding utf8
}