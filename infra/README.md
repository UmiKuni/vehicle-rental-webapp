# CarRental Platform — Azure Infrastructure (Terraform)

Declarative Azure infrastructure for the `.NET 9` CarRental API (`be/src/Host/CarRental.Api/CarRental.Api.csproj`) and both React SPAs (`fe/` customer app and `admin-portal/` admin app), designed for Azure for Students cost optimization (Azure Static Web Apps Free Tier + Container Apps Consumption + PostgreSQL Flexible Server `B_Standard_B1ms` + external Upstash Redis Free Tier).

## Files

- `infra/providers.tf` — Terraform (`>= 1.6.0`) and `hashicorp/azurerm` (`~> 4.0`) provider configuration
- `infra/backend.tf` — Azure Blob Storage remote state backend (`azurerm`)
- `infra/variables.tf` — Input variable definitions and validation rules
- `infra/main.tf` — Resource Group, ACR, PostgreSQL Flexible Server 17 (`POSTGIS`, `BTREE_GIST`, `UUID-OSSP`, `PG_TRGM`), Log Analytics, Container Apps Environment & App, Key Vault, and two Azure Static Web Apps (`carrental-<env>-fe` and `carrental-<env>-admin`)
- `infra/outputs.tf` — Exported endpoints, Static Web App URLs/tokens, and resource identifiers
- `infra/terraform.tfvars.example` — Safe template for local secret/override configuration
- `infra/SECRETS_SETUP.md` — Detailed setup guide for obtaining and configuring all secrets, webhooks, OAuth, and GitHub Actions variables
- `infra/environments/staging.tfvars` — Non-secret staging overrides (Free Static Web Apps, scale-to-zero API, `B_Standard_B1ms`, `Basic` ACR)
- `infra/environments/production.tfvars` — Non-secret production overrides (Standard Static Web Apps, always-on `min_replicas = 1`, `GP_Standard_D2ds_v5`, geo-redundant backups, Key Vault purge protection)

## Prerequisites

- Terraform `>= 1.6.0`
- Azure CLI (`az login` and `az account set --subscription "<SUBSCRIPTION_ID>"`)
- Azure permissions: because Key Vault uses Azure RBAC (`rbac_authorization_enabled = true`), the deploying account or CI/CD Service Principal needs `Owner` or `Contributor` + `User Access Administrator` on the subscription/resource group to manage Key Vault role assignments

## 1. One-Time Remote State Bootstrap

Before running `terraform init` with the remote backend, create the state Storage Account and Blob Container:

```powershell
az group create --name rg-carrental-tfstate --location southeastasia

az storage account create `
  --name carrentaltfstate `
  --resource-group rg-carrental-tfstate `
  --location southeastasia `
  --sku Standard_LRS `
  --encryption-services blob `
  --min-tls-version TLS1_2 `
  --allow-blob-public-access false

az storage container create `
  --name tfstate `
  --account-name carrentaltfstate `
  --auth-mode login
```

If `carrentaltfstate` is already taken globally, pick a unique name and pass `-backend-config="storage_account_name=<your_unique_name>"` to `terraform init`.

## 2. Configure Variables

Copy `infra/terraform.tfvars.example` to `infra/terraform.tfvars` (gitignored) and fill in your secrets (see [SECRETS_SETUP.md](./SECRETS_SETUP.md) for where to obtain every value, webhook URLs, and two-pass setup instructions):

- `azure_subscription_id`
- `postgres_admin_password` (>= 12 characters)
- `jwt_signing_key` (>= 32 characters, required by `UsersModule`)
- `upstash_redis_connection_string` (optional — Upstash TLS string `host:6379,password=...,ssl=True,abortConnect=False`; omit to run with in-memory fallback)
- `cloudinary_cloud_name`, `cloudinary_api_key`, `cloudinary_api_secret` (optional — set all three together, or leave all empty for in-memory storage)
- `oauth_google_client_id`, `oauth_google_client_secret`, `oauth_google_allowed_redirect_uris` (optional — set `oauth_google_client_id` for Google ID-token login; also set `oauth_google_client_secret` and `oauth_google_allowed_redirect_uris` for authorization code flow)
- `notifications_frontend_base_url` (optional — public frontend URL used for email verification and password reset links; leave empty to automatically use the provisioned customer frontend Static Web App URL `frontend_url`)
- `static_web_app_location` (optional — Azure region for Static Web Apps; defaults to `eastasia` because `southeastasia` is not supported by Azure Static Web Apps)
- `static_web_app_sku_tier` (optional — `Free` in staging, `Standard` in production)
- `cors_allowed_origins` (optional — extra CORS origins such as localhost or custom domains; both provisioned Static Web App URLs are appended automatically)
- `notifications_smtp_*` (optional — set `notifications_smtp_host` and `notifications_smtp_from_address` together for SMTP email notifications and verification/reset emails; include `notifications_smtp_username` when `notifications_smtp_password` is set)
- `notifications_twilio_*` (optional — set `notifications_twilio_account_sid`, `notifications_twilio_auth_token`, and either `notifications_twilio_from_number` or `notifications_twilio_messaging_service_sid` for SMS notifications)
- `payments_use_mock_gateway`, `payments_webhook_secret`, `vnpay_*`, `paypal_*`, `stripe_*`, `transfer_*` (optional — `payments_use_mock_gateway` defaults to `false` to override `appsettings.Development.json` in staging; configure credentials per enabled gateway)
- `name_suffix` (optional 1–6 lowercase alphanumeric characters if default ACR/PostgreSQL/Key Vault names collide globally)

## 3. Plan & Apply

```powershell
cd infra
terraform init
terraform plan -var-file="environments/staging.tfvars" -out=tfplan
terraform apply tfplan
```

After the first apply:

1. Initialize extensions on the `carrental` database using `be/scripts/init-db.sql` (or EF Core migrations).
2. Build and push the `carrental-api` image to ACR and deploy it to the Container App (run the `Backend CD (Staging)` workflow). Keep `container_image` at its quickstart default for the first apply, because the new ACR is still empty.
3. Once an image that serves `GET /health` is deployed, set `enable_health_probes = true` in `infra/terraform.tfvars` and re-apply so Container Apps enables HTTP liveness and readiness probes.

Notes:

- After creation, Terraform ignores the container image (`lifecycle.ignore_changes`). The CD pipeline owns the image tag, so re-applying Terraform never rolls the app back.
- The CD workflows hardcode `rg-carrental-staging`, `carrentalstagingacr`, `carrental-staging-api`, `carrental-staging-fe`, and `carrental-staging-admin`. If you set `name_suffix`, update `ACR_NAME` / `ACR_LOGIN_SERVER` in `.github/workflows/backend-cd-staging.yml` to match.
- The CD Service Principal (`AZURE_CREDENTIALS`) only needs `Contributor` on `rg-carrental-staging`. Run `terraform apply` with your own Owner account, since the Key Vault role assignment needs `Owner` / `User Access Administrator`.

## 4. Frontend Static Web Apps & CD Workflows

Terraform provisions two Azure Static Web Apps inside `rg-carrental-<env>`:

- Customer frontend (`fe/`): `carrental-<env>-fe` (`frontend_url` output)
- Admin portal (`admin-portal/`): `carrental-<env>-admin` (`admin_portal_url` output)

Both provisioned HTTPS origins are automatically wired into the backend Container App's `Cors__AllowedOrigins__*` list, and `Notifications__FrontendBaseUrl` automatically defaults to `frontend_url` unless overridden in `notifications_frontend_base_url`.

SPA deep-link routing and caching rules are configured via `fe/public/staticwebapp.config.json` and `admin-portal/public/staticwebapp.config.json`.

Two GitHub Actions staging workflows deploy the frontends using the existing `AZURE_CREDENTIALS` secret (resolving the API FQDN, Static Web App hostnames, and deployment tokens dynamically via Azure CLI):

- `.github/workflows/frontend-cd-staging.yml` — triggered on pushes to `main` touching `fe/**` (or manual dispatch)
- `.github/workflows/admin-portal-cd-staging.yml` — triggered on pushes to `main` touching `admin-portal/**` (or manual dispatch)

Optional GitHub repository variables/secrets for `.github/workflows/frontend-cd-staging.yml`:

- `VITE_APP_NAME` (defaults to `Vehicle Rental`)
- `VITE_GOONG_API_KEY`
- `VITE_GOONG_MAPTILES_KEY`
- `VITE_GOOGLE_CLIENT_ID`

If Google Sign-In is enabled (`VITE_GOOGLE_CLIENT_ID` / `oauth_google_client_id`), add the `frontend_url` output (`https://<name>.azurestaticapps.net`) to **Authorized JavaScript origins** in Google Cloud Console.
