cd C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory\src\Factory.CLI\Commands
Get-ChildItem *.cs | ForEach-Object {
    $content = Get-Content $_ -Raw
    if ($content -notmatch 'using System\.ComponentModel;') {
        $content = $content -replace 'namespace Factory\.CLI\.Commands;', "namespace Factory.CLI.Commands;`n`nusing System.ComponentModel;"
        Set-Content $_ $content
        Write-Host "Updated $_"
    }
}