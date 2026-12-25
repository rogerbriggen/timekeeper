# Running Timekeeper in Azure

For one user, secure and cheap. The commands are for PowerShell 7 with the
[Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) and Docker on your PC.

There are two ways:

| | [Small VM](#small-vm-about-chf-13-per-month) | [App Service Free](#app-service-free-chf-0-with-limits) |
|---|---|---|
| Cost per month | about CHF 13 | CHF 0 |
| Database | SQLite on the disk of the VM | free Azure SQL Database |
| Speed | always at once | up to about a minute for the first sync after a break |
| Limits | none that matter for one user | database online for about 41 hours per month, no SLA, no own domain |
| Maintenance | update the image about once a month | Azure updates .NET and the database, you update only Timekeeper |

The app works offline in both cases, so a slow or missing server delays only the sync. Take the VM if iPhone shortcuts must
always work at once or if you use the app all day long; otherwise the free variant is enough. You can change later: a
device which gets the address of another server uploads all its entries there, as soon as you have entered the key of that
server and turned sync on again. Only old entries with a
[date outside the limits](architecture/DomainAndSync.md#dates-outside-the-limits) are not taken over.

SQLite does not work on App Service and Container Apps: their persistent storage is a network share, on which its locks are
unreliable ("database is locked", in the worst case a damaged file). Azure Bastion, Application Gateway, Front Door,
Key Vault and Azure Backup are not needed for one user; most of them cost more than the VM.

# Small VM: about CHF 13 per month

A small Linux VM has a real disk for SQLite and runs the same Docker setup as at home, with
[Caddy](https://caddyserver.com) in front for HTTPS.

| Part (Switzerland North) | CHF per month |
|--------------------------|--------------:|
| VM `Standard_B2ats_v2` (2 vCPU, 1 GiB) | 7.20 |
| Standard SSD, 32 GB | 2.70 |
| Public IPv4 address | 3.10 |
| Entra ID Free, certificate, DNS name `*.cloudapp.azure.com` | 0.00 |
| **Total** | **about 13.00** |

List prices of 2026-12-25 without VAT, 730 hours; check them in the [calculator](https://azure.microsoft.com/pricing/calculator/).
West Europe is about CHF 1 cheaper.

## 1. Choose names

```powershell
az login
$rg = "timekeeper"; $location = "switzerlandnorth"
$label = "<unique name, for example timekeeper-4711>"
$hostName = "$label.$location.cloudapp.azure.com"
$tenantId = ""; $appId = ""; $userId = ""
```

## 2. Entra sign-in (optional)

Without this step the app uses only the API key. That is secure too, but you have to enter the key on every device.
With Entra you sign in with your Microsoft account, including its multi-factor authentication.

```powershell
$tenantId = az account show --query tenantId -o tsv
$userId = az ad signed-in-user show --query id -o tsv
$appId = az ad app create --display-name Timekeeper --sign-in-audience AzureADMyOrg `
  --web-redirect-uris "https://$hostName/api/auth/callback" --enable-id-token-issuance true --query appId -o tsv
az ad sp create --id $appId
```

Only the account `$userId` can sign in. It gets the same data as the API key. There is no client secret which could leak
or expire. Turn on multi-factor authentication for this account; the free *security defaults* of Entra are enough.

## 3. Create the VM

```powershell
az group create -n $rg -l $location
az vm create -g $rg -n timekeeper --image Canonical:ubuntu-24_04-lts:server:latest --size Standard_B2ats_v2 `
  --storage-sku StandardSSD_LRS --admin-username azureuser --generate-ssh-keys `
  --public-ip-sku Standard --public-ip-address-dns-name $label --nsg-rule NONE `
  --enable-agent true --patch-mode AutomaticByPlatform
az network nsg rule create -g $rg --nsg-name timekeeperNSG -n web --priority 100 --protocol Tcp --destination-port-ranges 80 443
```

Only HTTP and HTTPS are open; Azure installs security updates of the system itself. Open SSH just for your own address
and only while you need it:

```powershell
$myIp = Invoke-RestMethod https://api.ipify.org
az network nsg rule create -g $rg --nsg-name timekeeperNSG -n ssh --priority 110 --protocol Tcp --destination-port-ranges 22 --source-address-prefixes $myIp
```

## 4. Install Timekeeper

In the folder of this repository. The image is built on your PC, because the VM is too small for that.

```powershell
$apiKey = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$stampKey = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
@"
COMPOSE_FILE=compose.yaml:compose.https.yaml
TIMEKEEPER_HOST=$hostName
TIMEKEEPER_API_KEY=$apiKey
TIMEKEEPER_STAMP_API_KEY=$stampKey
TIMEKEEPER_ENTRA_TENANT_ID=$tenantId
TIMEKEEPER_ENTRA_CLIENT_ID=$appId
TIMEKEEPER_ENTRA_USER_OBJECT_ID=$userId
"@ | Set-Content azure.env

docker build --pull --platform linux/amd64 -t timekeeper .
docker save timekeeper -o timekeeper.tar

$vm = "azureuser@$hostName"
ssh $vm "sudo apt-get update && sudo apt-get install -y docker.io docker-compose-v2 && mkdir -p timekeeper"
scp -C compose.yaml compose.https.yaml timekeeper.tar "${vm}:timekeeper/"
scp azure.env "${vm}:timekeeper/.env"
ssh $vm "cd timekeeper && chmod 600 .env && sudo docker load -i timekeeper.tar && rm timekeeper.tar && sudo docker compose up -d --no-build"
az network nsg rule delete -g $rg --nsg-name timekeeperNSG -n ssh
```

There are two keys: the API key gives access to everything, the stamp key can only add timestamps and is meant for iPhone
shortcuts. Leave empty what you do not need: with Entra the API key (`$apiKey = ""`), because then nobody can read or change
your entries without your Microsoft account, and without shortcuts the stamp key (`$stampKey = ""`).

Put the keys into your password manager, then delete `azure.env` and `timekeeper.tar`.

Open `https://<host name>`, install the app, and under *Settings* either choose *Sign in with Microsoft* or turn on sync
and enter the API key. iPhone shortcuts cannot sign in with Microsoft; give them the stamp key. The sign-in removes an API key
which was entered in the app before.

## 5. Operate

- **Cost alert:** in the portal under *Cost Management → Budgets*, create a budget of CHF 20 with an e-mail at 80 %. It only
  informs, it does not stop anything.
- **Update, about once a month:** the image contains .NET, which is not covered by the updates of the VM. Open SSH as in
  step 3, repeat step 4 without creating a new `azure.env`, and run `sudo docker compose pull caddy` before `up`.
- **Backup:** each synced device has all entries and fills an empty server again, except with old entries whose
  [date is outside the limits](architecture/DomainAndSync.md#dates-outside-the-limits). For a copy of the server, open SSH and run:

  ```powershell
  ssh $vm "cd timekeeper && sudo docker compose stop timekeeper && sudo docker compose cp timekeeper:/data ./backup; sudo docker compose start timekeeper && sudo chown -R azureuser backup"
  scp -r "${vm}:timekeeper/backup" .
  ```

  The copy contains your data and the keys of the sessions, so keep it private. To restore, see the [README](../README.md#backup-and-restore).
- **Lost device:** entries on the device cannot be deleted remotely. Lock the server for it: change both keys in `.env`, and
  end all Entra sessions with `sudo docker compose exec timekeeper rm -r /data/keys`; then run `sudo docker compose up -d --force-recreate`.
- **Remove everything:** `az group delete -n timekeeper` and `az ad app delete --id $appId`.

## What protects your data on the VM

- HTTPS only, with a certificate which Caddy renews itself. The server is not reachable past Caddy, and browsers which know the
  app refuse HTTP.
- A strict `Content-Security-Policy` keeps foreign scripts out of the app, and other sites cannot embed it.
- The API rejects every call without a key or a session. The keys have 256 bits and cannot be guessed. The stamp key in a
  shortcut can add timestamps, but not read, change or delete any.
- With Entra the browser gets only a session cookie which scripts cannot read. It ends after 90 days, or at once if you
  change the allowed account. Blocking the account in Entra alone does not end a running session.
- SSH is closed except during maintenance and accepts only your key. Azure encrypts the disk at rest.

# App Service Free: CHF 0, with limits

The server runs in the App Service plan F1, the data is in the free tier of Azure SQL Database. The server signs in to the
database with a managed identity, so there is no database password.

Tested were the server against SQL Server 2022 in a container and the options of the commands below, not yet a complete
installation in Azure. In particular, Microsoft does not state explicitly that F1 supports managed identities. Its
[list of limits](https://learn.microsoft.com/azure/azure-resource-manager/management/azure-subscription-service-limits#azure-app-service-limits)
names no restriction, and an [official template](https://github.com/Azure/azure-quickstart-templates/tree/master/quickstarts/microsoft.web/web-app-managed-identity-sql-db)
combines the two.

## Limits

As of 2026-12-25, see [F1](https://learn.microsoft.com/azure/azure-resource-manager/management/azure-subscription-service-limits#azure-app-service-limits)
and [free database](https://learn.microsoft.com/azure/azure-sql/database/free-tier):

- **Database time:** 100,000 vCore seconds per month. The database needs at least 0.68 vCores while it is online, so it can be
  online for about 41 hours. It pauses after 15 minutes without a connection, plus 1 to 10 minutes. That is enough for about
  100 to 150 separate uses per month, or 5 to 7 per working day; uses within the same quarter of an hour count once.
- **If the time is used up,** the database stays off until the next month. It does not cost anything (`AutoPause` below), the app
  continues to work offline and syncs later, but iPhone shortcuts fail.
- **Cold start:** the server stops when it is not used, and the paused database needs up to about a minute. The app itself
  appears before that; the sync waits. An iPhone shortcut may give up in the meantime. If it reports an error, check in the app
  whether the timestamp is there before you repeat it.
- **App Service F1:** 60 CPU minutes per day, at most 3 within 5 minutes, 1 GB of memory and storage, 165 MB of outgoing data per
  day. The app needs about 3 MB for each installation or update. If a limit is reached, Azure stops the app until the
  limit is reset, in most cases the next day.
- **No own domain**, only `*.azurewebsites.net`, and **no SLA** for either part.
- Only requests with a key or a session use the database. Visits of strangers and `/health` do not wake it up.

## 1. Create the app and the database

```powershell
az login
$rg = "timekeeper-free"; $location = "switzerlandnorth"
$app = "<unique name, for example timekeeper-4711>"
$tenantId = ""; $appId = ""; $entraUser = ""

az group create -n $rg -l $location
az appservice plan create -g $rg -n timekeeper -l $location --is-linux --sku F1
az webapp create -g $rg -p timekeeper -n $app --runtime "DOTNETCORE:11.0" --https-only true --basic-auth Disabled --assign-identity "[system]"
az webapp config set -g $rg -n $app --startup-file "dotnet Timekeeper.Server.dll" --ftps-state Disabled --min-tls-version 1.2
$hostName = az webapp show -g $rg -n $app --query defaultHostName -o tsv

$adminId = az ad signed-in-user show --query id -o tsv
$adminName = az ad signed-in-user show --query userPrincipalName -o tsv
az sql server create -g $rg -n $app -l $location --enable-ad-only-auth --external-admin-principal-type User `
  --external-admin-name $adminName --external-admin-sid $adminId --minimal-tls-version 1.2
az sql server firewall-rule create -g $rg -s $app -n azure --start-ip-address 0.0.0.0 --end-ip-address 0.0.0.0
az sql db create -g $rg -s $app -n timekeeper --edition GeneralPurpose --family Gen5 --capacity 2 --compute-model Serverless `
  --use-free-limit true --free-limit-exhaustion-behavior AutoPause --backup-storage-redundancy Local
```

If the region has no free capacity, delete the group and take another region for everything. The region of the first free
database applies to all free databases of the subscription. Without `--use-free-limit` the database costs money.

## 2. Let the app into the database

In the [portal](https://portal.azure.com) open the database `timekeeper`, choose *Query editor*, sign in with Microsoft Entra
and allow your IP address if it asks for that. Run this with the name of your app:

```sql
CREATE USER [timekeeper-4711] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [timekeeper-4711];
ALTER ROLE db_datawriter ADD MEMBER [timekeeper-4711];
ALTER ROLE db_ddladmin ADD MEMBER [timekeeper-4711];
```

`db_ddladmin` is needed because the server creates and updates its tables itself. Afterwards close the editor, since an open
connection keeps the database online, and delete the firewall rule for your address under *Networking* of the SQL server.

## 3. Entra sign-in (optional)

As with the VM, but the host name is another one:

```powershell
$tenantId = az account show --query tenantId -o tsv
$entraUser = $adminId
$appId = az ad app create --display-name "Timekeeper Free" --sign-in-audience AzureADMyOrg `
  --web-redirect-uris "https://$hostName/api/auth/callback" --enable-id-token-issuance true --query appId -o tsv
az ad sp create --id $appId
```

## 4. Configure and install

In the folder of this repository, with the [.NET 11 SDK](https://dotnet.microsoft.com/download):

```powershell
$apiKey = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$stampKey = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$settings = [ordered]@{
  ASPNETCORE_FORWARDEDHEADERS_ENABLED = "true"
  Timekeeper__ApiKey = $apiKey
  Timekeeper__StampApiKey = $stampKey
  Timekeeper__Database = "SqlServer"
  Timekeeper__SqlServerConnectionString = "Server=tcp:$app.database.windows.net,1433;Database=timekeeper;Authentication=Active Directory Managed Identity;Encrypt=True;Connect Timeout=30;Pooling=False"
  Timekeeper__KeysPath = "/home/timekeeper/keys"
  Timekeeper__Entra__TenantId = $tenantId
  Timekeeper__Entra__ClientId = $appId
  Timekeeper__Entra__UserObjectId = $entraUser
}
New-Item -ItemType Directory -Force artifacts/azure | Out-Null
$settings | ConvertTo-Json | Set-Content artifacts/azure/settings.json
az webapp config appsettings set -g $rg -n $app --settings "@artifacts/azure/settings.json" -o none

dotnet publish src/Timekeeper.Server -c Release -r linux-x64 --self-contained false -o artifacts/azure/publish
Compress-Archive artifacts/azure/publish/* artifacts/azure/timekeeper.zip -Force
az webapp deploy -g $rg -n $app --type zip --src-path artifacts/azure/timekeeper.zip
```

`Pooling=False` closes each connection at once. A pooled one would stay open for some minutes and keep the database online.
Only `/home` is persistent; the folder `keys` there is what keeps the Entra sessions valid after a restart.

As with the VM, leave the API key empty if you use Entra, and the stamp key if you have no shortcuts. Put the keys into your
password manager, then delete the folder `artifacts/azure`. Open `https://<host name>` and continue
as with the VM. The first sync takes the longest, because it also creates the tables.

If the sync does not work, look at the log with `az webapp log tail -g $rg -n $app`. *Login failed* means that step 2 is
missing or that the name differs. Should the managed identity not work in F1, use a SQL login with a long random password
and the same three roles instead: allow SQL authentication on the server and replace `Authentication=...` by
`User ID=...;Password=...`.

## 5. Operate

- **Watch the free amount:** the overview of the database shows what remains of it. Under *Metrics* create an alert for
  *Free amount remaining* below 10,000 vCore seconds.
- **Update Timekeeper:** delete `artifacts/azure` and repeat the last three commands of step 4. Azure updates .NET itself.
- **Backup:** Azure keeps backups for seven days. A restored database is not free any more, so delete it when it is no
  longer needed. Each synced device also has all entries and fills an empty server again, except with old entries whose
  [date is outside the limits](architecture/DomainAndSync.md#dates-outside-the-limits).
- **Lost device:** change `Timekeeper__ApiKey` and `Timekeeper__StampApiKey`, and set `Timekeeper__KeysPath` to a new folder,
  for example `/home/timekeeper/keys2`, which ends all Entra sessions.
- **Remove everything:** `az group delete -n timekeeper-free` and `az ad app delete --id $appId`.

## What protects your data in App Service

- HTTPS only, with a certificate of Azure. The API rejects every call without a key or a session, and the same headers protect
  the app, as with the VM.
- The database accepts only Entra identities: yours as administrator and that of the app, which can only read and write data
  and change tables. No password exists which could leak.
- The firewall rule `0.0.0.0` lets all Azure services reach the SQL server, also those of other customers, because F1 has no
  private network. They still cannot sign in. Everything else on the internet is blocked.
- The keys are in the settings of the app, which only accounts with write access to your subscription can read. FTP and
  deployment passwords are turned off.
- Azure encrypts the database and its backups. The folder with the session keys is on the encrypted storage of App Service.
