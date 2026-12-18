param([int]$Par, [int]$Seconds = 20)
$authors = (1..50 | ForEach-Object { "'Author {0:0000}'" -f $_ }) -join ','
$sql = "SELECT Id, Author, [Text] FROM Quotes WHERE IsDeleted = 0 AND Author IN ($authors) ORDER BY Id"
$cs = 'Server=localhost,14342;Database=Quotes;User Id=sa;Password=Lab!Passw0rd#7;TrustServerCertificate=True;Encrypt=True'
$script = {
  param($cs, $sql, $seconds)
  $c = New-Object System.Data.SqlClient.SqlConnection $cs; $c.Open()
  $end = [DateTime]::UtcNow.AddSeconds($seconds); $n = 0; $rows = 0
  while ([DateTime]::UtcNow -lt $end) {
    $cmd = $c.CreateCommand(); $cmd.CommandText = $sql
    $r = $cmd.ExecuteReader()
    while ($r.Read()) { $null = $r.GetInt32(0); $null = $r.GetString(1); $null = $r.GetString(2); $rows++ }
    $r.Close(); $n++
  }
  $c.Close(); "$n $rows"
}
$jobs = 1..$Par | ForEach-Object { Start-Job -ScriptBlock $script -ArgumentList $cs, $sql, $Seconds }
$out = $jobs | Wait-Job | Receive-Job
$jobs | Remove-Job
$q = ($out | ForEach-Object { [int]($_ -split ' ')[0] } | Measure-Object -Sum).Sum
"parallel=$Par : $q queries in $Seconds s = {0:N1} queries/s" -f ($q / $Seconds)
