# Running piece 39 on Azure SQL Database

The Docker run shows the textbook behaviour (locking). Azure SQL Database behaves differently for
`READ COMMITTED` because it ships with `READ_COMMITTED_SNAPSHOT` turned on. Running the same scripts
there is the point of this guide.

Status: the Docker steps in the README were run and verified. The Azure commands below were written
from the installed `az` 2.94.1 help output and were **not run** against a real subscription, because
creating cloud resources needs your account and your approval. If a flag has changed, `az sql db create --help`
is the reference.

## 1. Create the resources (PowerShell)

Pick your own names. The server name must be globally unique and lowercase.

```powershell
az login
$rg     = "rg-isolab"
$server = "isolab-yourinitials-01"
$loc    = "centralindia"
$user   = "isolabadmin"
# Read the password into a variable; never type it into a file or commit it.
$env:AZPW = Read-Host "Choose an admin password (12+ chars, upper, lower, digit, symbol)"

az group create --name $rg --location $loc
az sql server create --name $server --resource-group $rg --location $loc --admin-user $user --admin-password $env:AZPW
az sql db create --name IsoLab --server $server --resource-group $rg --edition GeneralPurpose --compute-model Serverless --family Gen5 --capacity 1 --use-free-limit --free-limit-exhaustion-behavior AutoPause
```

The free offer allows one free serverless database per subscription. If your subscription already
used it, drop the `--use-free-limit ...` part and expect a small charge; delete the resource group when done.

## 2. Let your PC through the firewall

```powershell
$myIp = (Invoke-RestMethod https://api.ipify.org)
az sql server firewall-rule create --resource-group $rg --server $server --name my-pc --start-ip-address $myIp --end-ip-address $myIp
```

This sends your public IP to a third-party service (ipify) just to read it back. You can instead open the
Azure portal, go to the server's Networking page and add your client IP there.

## 3. Run the scripts from the Docker container

Start the Docker lab container once (README step 1) and reuse its `sqlcmd` for Azure. Files 01 is skipped:
Azure created the database in step 1. The password travels in the `SQLCMDPASSWORD` variable, not on the command line.

```powershell
$az = "docker exec -e SQLCMDPASSWORD=$env:AZPW iso-lab /opt/mssql-tools18/bin/sqlcmd -S tcp:$server.database.windows.net,1433 -U $user -d IsoLab -b -W"
Invoke-Expression "$az -i /lab/02-tables-and-reset.sql"
```

Then run the anomaly pairs exactly like the README, replacing the connection part with `$az`. Check first:

```sql
SELECT name, is_read_committed_snapshot_on FROM sys.databases WHERE name = DB_NAME();
```

Expected on Azure: `is_read_committed_snapshot_on = 1`.

## 4. What should differ from Docker

| Experiment | Docker default (RCSI off) | Azure default (RCSI on) |
|---|---|---|
| Dirty read at `READ UNCOMMITTED` | sees 500 | sees 500 (same) |
| Dirty read at `READ COMMITTED` | B waits about 12 seconds, reads 1000 | B does not wait, reads 1000 |
| Non-repeatable read at `READ COMMITTED` | happens | still happens |
| Phantom at `REPEATABLE READ` | happens | happens |
| Phantom at `SERIALIZABLE` | B waits | B waits (same) |

The Docker column was measured (see README). The Azure column is the expected result from the same
setting (`07-rcsi-azure-behaviour.sql` Section 1 reproduces it on Docker); write down what you actually see.

## 5. Clean up (stops all charges)

```powershell
az group delete --name $rg --yes --no-wait
Remove-Item Env:AZPW
```
