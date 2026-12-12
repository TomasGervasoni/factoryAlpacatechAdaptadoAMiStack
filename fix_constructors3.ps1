cd C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory\src\Factory.CLI\Commands
Get-ChildItem *.cs | Where-Object { $_.Name -ne 'BaseCommand.cs' } | ForEach-Object {
    $content = Get-Content $_ -Raw
    $content = $content -replace 'public protected ', 'public '
    Set-Content $_ $content
    Write-Host "Fixed $_"
}