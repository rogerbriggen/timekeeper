# Running Timekeeper in Azure

For one user, secure and cheap. The commands are for PowerShell 7 with the
[Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) and Docker on your PC.

## Recommendation: one small VM, about CHF 13 per month

The server stores its data in SQLite, which needs a real disk. A small Linux VM has one and runs the same Docker setup
as at home, with [Caddy](https://caddyserver.com) in front for HTTPS.

| Part (Switzerland North) | CHF per month |
|--------------------------|--------------:|
| VM `Standard_B2ats_v2` (2 vCPU, 1 GiB) | 7.20 |
| Standard SSD, 32 GB | 2.70 |
| Public IPv4 address | 3.10 |
| Entra ID Free, certificate, DNS name `*.cloudapp.azure.com` | 0.00 |
| **Total** | **about 13.00** |

List prices of 2026-12-25 without VAT, 730 hours; check them in the [calculator](https://azure.microsoft.com/pricing/calculator/).
West Europe is about CHF 1 cheaper.

Not recommended with the current version:

- **App Service and Container Apps:** their persistent storage is a network share, on which SQLite locks are unreliable
  ("database is locked", in the worst case a damaged file). App Service B1 would also cost about CHF 12.
- **App Service Free with the free Azure SQL Database** would cost nothing, but the server would first have to support SQL Server.
- Azure Bastion, Application Gateway, Front Door, Key Vault and Azure Backup are not needed for one user; most of them
  cost more than the VM.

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
@"
COMPOSE_FILE=compose.yaml:compose.https.yaml
TIMEKEEPER_HOST=$hostName
TIMEKEEPER_API_KEY=$apiKey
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

Put the API key into your password manager, then delete `azure.env` and `timekeeper.tar`. If you use Entra and no iPhone
shortcuts, leave `TIMEKEEPER_API_KEY` empty: then nobody gets in without your Microsoft account.

Open `https://<host name>`, install the app, and under *Settings* either choose *Sign in with Microsoft* or turn on sync
and enter the API key. iPhone shortcuts always use the API key.

## 5. Operate

- **Cost alert:** in the portal under *Cost Management → Budgets*, create a budget of CHF 20 with an e-mail at 80 %. It only
  informs, it does not stop anything.
- **Update, about once a month:** the image contains .NET, which is not covered by the updates of the VM. Open SSH as in
  step 3, repeat step 4 without creating a new `azure.env`, and run `sudo docker compose pull caddy` before `up`.
- **Backup:** each synced device has all entries and fills an empty server again. For a copy of the server, open SSH and run:

  ```powershell
  ssh $vm "cd timekeeper && sudo docker compose stop timekeeper && sudo docker compose cp timekeeper:/data ./backup; sudo docker compose start timekeeper && sudo chown -R azureuser backup"
  scp -r "${vm}:timekeeper/backup" .
  ```

  The copy contains your data and the keys of the sessions, so keep it private. To restore, see the [README](../README.md#backup-and-restore).
- **Lost device:** entries on the device cannot be deleted remotely. Lock the server for it: change the API key in `.env`, and
  end all Entra sessions with `sudo docker compose exec timekeeper rm -r /data/keys`; then run `sudo docker compose up -d --force-recreate`.
- **Remove everything:** `az group delete -n timekeeper` and `az ad app delete --id $appId`.

## What protects your data

- HTTPS only, with a certificate which Caddy renews itself. The server is not reachable past Caddy.
- The API rejects every call without the key or a session. The key has 256 bits and cannot be guessed.
- With Entra the browser gets only a session cookie which scripts cannot read. It ends after 90 days, or at once if you
  change the allowed account. Blocking the account in Entra alone does not end a running session.
- SSH is closed except during maintenance and accepts only your key. Azure encrypts the disk at rest.
