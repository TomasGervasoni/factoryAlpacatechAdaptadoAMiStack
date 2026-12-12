cd C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory\src\Factory.CLI\Commands
Get-ChildItem *.cs | Where-Object { $_.Name -ne 'BaseCommand.cs' } | ForEach-Object {
    $content = Get-Content $_ -Raw
    # Replace various constructor patterns with parameterless one
    $content = $content -replace 'public\s+\w+\s*\(IServiceProvider services\)\s*:\s*base\(services\)\s*\{\s*\}', 'public $&' -replace 'public\s+(\w+)\s*\(IServiceProvider services\)\s*:\s*base\(services\)\s*\{\s*\}', 'protected $1() : base() { }'
    $content = $content -replace 'public\s+(\w+)\s*\(IServiceProvider services\)\s*:\s*base\(services\)', 'protected $1() : base()'
    Set-Content $_ $content
    Write-Host "Updated $_"
}