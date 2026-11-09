import urllib.request
import json

# Test GET /api/civic/elections when API runs
# Or test using SqlClient in PowerShell via file
ps_code = """
Add-Type -Path "C:\\Users\\joshu\\source\\repos\\Coffeehouse\\Coffeehouse.Api\\bin\\Debug\\net10.0\\Microsoft.Data.SqlClient.dll"
$cs = "Server=tcp:127.0.0.1,14333;Database=Coffeehouse;User Id=sa;Password=fg!F+UTIds_qU+Og*6plUYSG;TrustServerCertificate=True;Encrypt=True;"
$conn = New-Object Microsoft.Data.SqlClient.SqlConnection($cs)
try {
    $conn.Open()
    $cmd = $conn.CreateCommand()
    $cmd.CommandText = "SELECT c.Id, e.Name AS ElectionName, c.OfficeName, c.OcdId FROM Contests c JOIN Elections e ON c.ElectionId = e.Id"
    $r = $cmd.ExecuteReader()
    while ($r.Read()) {
        Write-Output "$($r['Id']) | $($r['ElectionName']) | $($r['OfficeName']) | $($r['OcdId'])"
    }
} catch {
    Write-Output "DB Error: $_"
} finally {
    $conn.Close()
}
"""
with open("C:/Users/joshu/source/repos/Coffeehouse/ExcelGen/query_db.ps1", "w") as f:
    f.write(ps_code)
