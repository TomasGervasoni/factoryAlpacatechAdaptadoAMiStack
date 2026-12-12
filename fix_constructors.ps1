cd C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory\src\Factory.CLI\Commands
Get-ChildItem *.cs | Where-Object { $_.Name -ne 'BaseCommand.cs' } | ForEach-Object {
    $content = Get-Content $_ -Raw
    # Replace constructor with parameterless one
    $content = $content -replace 'protected\s+(\w+)\(IServiceProvider services\)\s*:\s*base\(services\)\s*\{[^}]*\}', 'protected $1() : base() { }'
    Set-Content $_ $content
    Write-Host "Updated $_"
}