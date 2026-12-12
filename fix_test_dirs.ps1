$files = @('SpecPhaseTests.cs', 'PlanPhaseTests.cs', 'ShipLearnOfflineTests.cs')
foreach ($file in $files) {
    $path = "C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory\tests\Factory.Core.Tests\$file"
    $content = Get-Content $path -Raw
    $content = $content -replace '_testDataPath = Path\.Combine\(Path\.GetTempPath\(\), "factory_test_" \+ Guid\.NewGuid\(\)\.ToString\("N"\)\[..8\]\);', '_testDataPath = Path.Combine(Path.GetTempPath(), "factory_test_" + Guid.NewGuid().ToString("N")[..8]);`n        Directory.CreateDirectory(_testDataPath);`n        Directory.CreateDirectory(Path.Combine(_testDataPath, "runs"));'
    Set-Content $path $content
    Write-Host "Fixed $file"
}