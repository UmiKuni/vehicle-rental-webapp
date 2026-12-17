# Terraform Secrets & Configuration Setup Guide

Step-by-step guide for populating every variable and secret in [terraform.tfvars.example](./terraform.tfvars.example) (copied to your gitignored `infra/terraform.tfvars`) plus the companion GitHub Actions secrets/variables.

> [!IMPORTANT]
> Never commit `infra/terraform.tfvars` to Git. It is ignored by `.gitignore` and holds live credentials.

---

## 1. Overview & Two-Pass Setup Order

Only **3 secrets** are strictly required to provision and boot the infrastructure (`azure_subscription_id`, `postgres_admin_password`, `jwt_signing_key`). Everything else is optional and falls back safely or stays disabled unless partially configured.

### Terraform Preconditions (All-or-Nothing Groups)

[main.tf](./main.tf) enforces strict preconditions so partial credentials fail fast during `terraform plan` / `apply`:

| Feature | Required Together (or Leave All Empty) | Fallback When Empty |
| :--- | :--- | :--- |
| **Upstash Redis** | `upstash_redis_connection_string` | In-memory cache/rate limiting |
| **Cloudinary** | `cloudinary_cloud_name`, `cloudinary_api_key`, `cloudinary_api_secret` | In-memory file storage |
| **Google OAuth** | `oauth_google_client_id` (plus `oauth_google_client_secret` / `oauth_google_allowed_redirect_uris` only if using auth-code flow) | Google login disabled |
| **SMTP Email** | `notifications_smtp_host` + `notifications_smtp_from_address` (plus `notifications_smtp_username` if `notifications_smtp_password` is set) | Email delivery skipped / failed |
| **Twilio SMS** | `notifications_twilio_account_sid` + `notifications_twilio_auth_token` + (`notifications_twilio_from_number` or `notifications_twilio_messaging_service_sid`) | App runs normally (no current flow sends SMS) |
| **VNPay** | `vnpay_tmn_code` + `vnpay_hash_secret` | VNPay gateway disabled |
| **PayPal** | `paypal_client_id` + `paypal_client_secret` (add `paypal_webhook_id` for webhooks) | PayPal gateway disabled |
| **Stripe** | `stripe_secret_key` (required if `stripe_publishable_key` or `stripe_webhook_secret` is set) | Stripe gateway disabled |
| **Bank Transfer / VietQR** | `transfer_bank_code` + `transfer_account_number` + `transfer_account_name` | Bank transfer gateway disabled |

### Recommended Two-Pass Order

Some third-party dashboards (Stripe/PayPal/VNPay/Transfer webhooks and Google OAuth origins) require your deployed Azure URLs, which do not exist until after the first `terraform apply`:

1. **Pass 1 — Initial Provisioning:**
   - Copy `infra/terraform.tfvars.example` to `infra/terraform.tfvars`.
   - Fill in the **Core Azure, PostgreSQL & JWT** values, plus any external credentials that don't depend on deployed URLs (Upstash, Cloudinary, SMTP, gateway API keys, Google Client ID).
   - Leave `enable_health_probes = false`, `notifications_frontend_base_url = ""`, and webhook IDs/secrets (`stripe_webhook_secret`, `paypal_webhook_id`, `transfer_webhook_secret`) empty for now.
   - Run `terraform init`, `terraform plan -var-file="environments/staging.tfvars" -out=tfplan`, and `terraform apply tfplan`.
   - Deploy the backend container image via `.github/workflows/backend-cd-staging.yml` and the frontends via `.github/workflows/frontend-cd-staging.yml` and `.github/workflows/admin-portal-cd-staging.yml`.
2. **Pass 2 — Webhooks, OAuth Origins & Health Probes:**
   - Retrieve your provisioned URLs:
     ```powershell
     terraform -chdir=infra output -raw container_app_url
     terraform -chdir=infra output -raw frontend_url
     terraform -chdir=infra output -raw admin_portal_url
     ```
   - Register webhook URLs (`https://<container_app_url>/api/payments/webhooks/...`) in Stripe, PayPal, VNPay, and SePay/Casso, and add `frontend_url` to Google Cloud Console's **Authorized JavaScript origins**.
   - Paste the returned webhook secrets into `infra/terraform.tfvars`, set `enable_health_probes = true`, and re-run `terraform plan` + `terraform apply`.

---

## 2. Core Azure, PostgreSQL & JWT (Required)

| Variable | Example / Format | Notes |
| :--- | :--- | :--- |
| `azure_subscription_id` | UUID | Run `az login` then `az account show --query id -o tsv`. |
| `project_name` | `"carrental"` | 3–16 lowercase alphanumeric characters. |
| `environment` | `"staging"` | `"staging"` or `"production"`. Overridden by `environments/*.tfvars`. |
| `location` | `"southeastasia"` | Azure region for Resource Group, ACR, PostgreSQL, Container Apps, Key Vault. |
| `name_suffix` | `""` | Optional 1–6 lowercase alphanumeric chars if default ACR, PostgreSQL, or Key Vault names are already taken globally. |
| `postgres_admin_username` | `"pgadmin"` | PostgreSQL administrator username. |
| `postgres_admin_password` | >= 12 characters | Strong password for PostgreSQL Flexible Server. |
| `jwt_signing_key` | >= 32 characters | Symmetric key required by `UsersModule`. |

Generate strong local secrets in PowerShell:

```powershell
# Generate a 24-char PostgreSQL password (avoid quotes/backslashes)
-join ((48..57 + 65..90 + 97..122) | Get-Random -Count 24 | ForEach-Object { [char]$_ })

# Generate a 64-byte base64 JWT signing key (88 characters)
$bytes = New-Object byte[] 64
[System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
[Convert]::ToBase64String($bytes)
```

---

## 3. Upstash Redis (Optional)

| Variable | Format |
| :--- | :--- |
| `upstash_redis_connection_string` | `<endpoint>:6379,password=<password>,ssl=True,abortConnect=False` |

1. Sign in to [Upstash Console](https://console.upstash.com/) and create a **Free Tier** Redis database (pick **Singapore (`ap-southeast-1`)** for lowest latency to Azure `southeastasia`).
2. Under **Connect your database → .NET / StackExchange.Redis**, copy the TLS connection string (`<host>:6379,password=...,ssl=True,abortConnect=False`).
   - If Upstash only displays a `rediss://default:<token>@<host>:6379` URI, convert it manually to:
     ```hcl
     upstash_redis_connection_string = "<host>:6379,password=<token>,ssl=True,abortConnect=False"
     ```
3. Leave `""` to run with the API's built-in in-memory fallback.

---

## 4. Cloudinary Media & KYC Storage (Optional)

| Variable | Where to Find |
| :--- | :--- |
| `cloudinary_cloud_name` | **Cloudinary Console → Programmable Media → Dashboard** (or **Settings → API Keys**) |
| `cloudinary_api_key` | **Settings → API Keys → API Key** |
| `cloudinary_api_secret` | **Settings → API Keys → API Secret** (click eye icon to reveal) |

- Must set **all three** together or leave **all three** empty `""` (empty falls back to in-memory storage, which resets on container restart).

---

## 5. CORS, Static Web Apps & Health Probes

| Variable | Default | Notes |
| :--- | :--- | :--- |
| `cors_allowed_origins` | `["http://localhost:3000", "http://localhost:3001"]` | Extra allowed CORS origins (localhost or custom domains). Both provisioned Static Web App URLs (`frontend_url` and `admin_portal_url`) are appended automatically by Terraform. |
| `static_web_app_location` | `"eastasia"` | Azure Static Web Apps region. `southeastasia` is not supported; valid values are `eastasia`, `westeurope`, `eastus2`, `centralus`, `westus2`. |
| `static_web_app_sku_tier` | `"Free"` | `"Free"` (staging) or `"Standard"` (production). Overridden by `environments/*.tfvars`. |
| `enable_health_probes` | `false` | Keep `false` on the very first apply (while `container_image` is the quickstart placeholder). Set `true` after deploying `CarRental.Api` via Backend CD so `/health` probes activate. |

---

## 6. Google OAuth (Optional)

| Variable | Value |
| :--- | :--- |
| `oauth_google_client_id` | `<id>.apps.googleusercontent.com` |
| `oauth_google_client_secret` | `GOCSPX-...` (optional; only needed for authorization-code exchange flow) |
| `oauth_google_allowed_redirect_uris` | `[]` (optional; only needed for authorization-code exchange flow) |

1. Open [Google Cloud Console](https://console.cloud.google.com/) and create/select a project.
2. Go to **Google Auth Platform** (or **APIs & Services → OAuth consent screen**):
   - Choose **External**, fill in App name, User support email, and Developer contact email.
   - While in **Testing** publishing status, add your test Gmail accounts under **Test users** (or publish to Production).
3. Go to **Clients → Create Client** (or **APIs & Services → Credentials → + Create Credentials → OAuth client ID**):
   - **Application type:** `Web application`
   - **Authorized JavaScript origins** (no trailing slash):
     - `http://localhost:3000`
     - `https://<your-fe-app>.azurestaticapps.net` (from `terraform -chdir=infra output -raw frontend_url`)
   - **Authorized redirect URIs:** leave empty — the React frontend uses Google Identity Services (`idToken` flow), not redirect-based authorization code flow.
4. Set `oauth_google_client_id` in `infra/terraform.tfvars`, and set the **exact same Client ID** as the GitHub Variable `VITE_GOOGLE_CLIENT_ID` (and in `fe/.env` for local dev).

---

## 7. Notifications (Frontend URL, SMTP Email, Twilio SMS)

### Frontend Base URL

| Variable | Value |
| :--- | :--- |
| `notifications_frontend_base_url` | Leave `""` to auto-use the provisioned `frontend_url`, or set a custom domain URL (e.g., `https://app.yourdomain.com`). |

### SMTP Email (`notifications_smtp_*`)

Requires `notifications_smtp_host` and `notifications_smtp_from_address` together; `notifications_smtp_username` is required whenever `notifications_smtp_password` is set.

#### Option A: Gmail SMTP (Free, real email delivery)
1. Enable **2-Step Verification** on the Gmail account (`myaccount.google.com/security`).
2. Create a 16-character **App Password** at `myaccount.google.com/apppasswords`.
3. Configure in `infra/terraform.tfvars`:
   ```hcl
   notifications_smtp_host            = "smtp.gmail.com"
   notifications_smtp_port            = 587
   notifications_smtp_enable_ssl      = true
   notifications_smtp_username        = "your-real-account@gmail.com"
   notifications_smtp_password        = "your16charapppass"
   notifications_smtp_from_address    = "your-real-account@gmail.com"
   notifications_smtp_from_name       = "CarRental"
   notifications_smtp_timeout_seconds = 30
   ```
   - **Use port `587` (STARTTLS)**, not `465`: .NET's `SmtpClient` does not support implicit TLS on `465`, and Azure Container Apps blocks port `25`.
   - `notifications_smtp_username` must be the real Gmail address that owns the App Password, and `notifications_smtp_from_address` should match it.

#### Option B: Mailtrap Sandbox (Staging / no real inbox delivery)
- Use credentials from [Mailtrap Email Testing](https://mailtrap.io/) (`sandbox.smtp.mailtrap.io`, port `587`, `enable_ssl = true`, Mailtrap username/password, and any `from_address` like `noreply@carrental.local`).

### Twilio SMS (`notifications_twilio_*`)

| Variable | Default / Notes |
| :--- | :--- |
| `notifications_twilio_account_sid` | Leave `""` if not using Twilio |
| `notifications_twilio_auth_token` | Leave `""` if not using Twilio |
| `notifications_twilio_from_number` | E.164 sender number (e.g., `+1...`) |
| `notifications_twilio_messaging_service_sid` | Alternative to `from_number` (`MG...`) |
| `notifications_twilio_base_url` | `"https://api.twilio.com"` |
| `notifications_twilio_default_country_code` | `"+84"` |

- **Safe to leave all empty:** No active flow or event consumer in the backend currently sends `NotificationType.SMS` (all notifications use `Email` and `InApp` SignalR).
- If you cannot sign up for Twilio now and later want SMS via another provider or mock sink without changing backend code, point `notifications_twilio_base_url` to a Twilio-compatible proxy/mock accepting `POST /2010-04-01/Accounts/{AccountSid}/Messages.json`.

---

## 8. Payment Gateways

### Global Payment Flags

| Variable | Default | Notes |
| :--- | :--- | :--- |
| `payments_use_mock_gateway` | `false` | Set `false` when using real/sandbox VNPay, PayPal, Stripe, or Transfer (overrides `appsettings.Development.json` when staging runs in `Development` mode). Set `true` to use the built-in mock gateway for demos without external keys. |
| `payments_webhook_secret` | `""` | Optional HMAC-SHA256 shared secret for the unified/mock webhook endpoint `POST /api/payments/webhook`. Leave `""` unless testing unified/mock webhooks. |

### VNPay (`vnpay_*`)

Precondition: set `vnpay_tmn_code` and `vnpay_hash_secret` together, or leave both `""`.

| Variable | Sandbox / Default Value |
| :--- | :--- |
| `vnpay_tmn_code` | Merchant Terminal Code (`vnp_TmnCode`) from [VNPay Sandbox Portal](https://sandbox.vnpayment.vn/devreg/) |
| `vnpay_hash_secret` | HMAC-SHA512 secret (`vnp_HashSecret`) from VNPay sandbox registration email/portal |
| `vnpay_base_url` | `"https://sandbox.vnpayment.vn/paymentv2/vpcpay.html"` (prod: `"https://pay.vnpay.vn/vpcpay.html"`) |
| `vnpay_api_url` | `"https://sandbox.vnpayment.vn/merchant_webapi/api/transaction"` (prod: `"https://pay.vnpay.vn/merchant_webapi/api/transaction"`) |

- **IPN Webhook URL to register with VNPay:**
  `GET https://<container_app_url>/api/payments/webhooks/vnpay`

### PayPal (`paypal_*`)

Precondition: set `paypal_client_id` and `paypal_client_secret` together, or leave both `""`.

| Variable | Value / Notes |
| :--- | :--- |
| `paypal_client_id` | From [PayPal Developer Dashboard](https://developer.paypal.com/dashboard/applications/sandbox) → **Apps & Credentials** → create/select REST app |
| `paypal_client_secret` | Secret from the same REST app |
| `paypal_webhook_id` | Webhook ID created under that app's **Webhooks** section (required to verify incoming PayPal webhooks) |
| `paypal_base_url` | `"https://api-m.sandbox.paypal.com"` (live: `"https://api-m.paypal.com"`) |
| `paypal_currency` | `"USD"` |
| `paypal_exchange_rate` | `25000` (VND to `paypal_currency` rate, must be `> 0`) |

- **Webhook URL to register in PayPal Dashboard:**
  `POST https://<container_app_url>/api/payments/webhooks/paypal`
- **Webhook events to subscribe:**
  - `PAYMENT.CAPTURE.COMPLETED`
  - `PAYMENT.CAPTURE.DENIED`
  - `PAYMENT.CAPTURE.DECLINED`
  - `CHECKOUT.ORDER.APPROVED`

### Stripe (`stripe_*`)

Precondition: `stripe_secret_key` is required whenever `stripe_publishable_key` or `stripe_webhook_secret` is set.

| Variable | Value / Notes |
| :--- | :--- |
| `stripe_secret_key` | `sk_test_...` (or `sk_live_...`) from [Stripe Dashboard](https://dashboard.stripe.com/apikeys) → **Developers → API keys** (keep **Test mode** toggled on for staging) |
| `stripe_publishable_key` | `pk_test_...` (optional) |
| `stripe_webhook_secret` | `whsec_...` signing secret from the deployed webhook destination (required so Stripe marks payments `Succeeded` instead of leaving them `Pending`) |
| `stripe_api_base_url` | `"https://api.stripe.com"` |
| `stripe_currency` | `"vnd"` (zero-decimal currency in Stripe) |

- **Webhook URL to create in Stripe Dashboard (Developers → Webhooks → Add destination):**
  `POST https://<container_app_url>/api/payments/webhooks/stripe`
- **Events to select:**
  - `checkout.session.completed`
  - `checkout.session.async_payment_succeeded`
  - `checkout.session.expired`
  - `checkout.session.async_payment_failed`
  - `payment_intent.payment_failed`
- Click **Reveal signing secret** in the Stripe Dashboard and copy that `whsec_...` (do not use the temporary `whsec_...` printed by local `stripe listen`).

### Bank Transfer / VietQR (`transfer_*`)

Precondition: set `transfer_bank_code`, `transfer_account_number`, and `transfer_account_name` together, or leave all three `""`.

| Variable | Value / Notes |
| :--- | :--- |
| `transfer_bank_code` | VietQR bank BIN or short code (e.g., `"VCB"`, `"MB"`, `"TCB"`, `"ACB"`) |
| `transfer_account_number` | Destination bank account number for QR generation |
| `transfer_account_name` | Account holder name shown on VietQR |
| `transfer_webhook_secret` | Shared API key / secret configured in SePay, Casso, or your VietQR webhook provider |

- **Webhook URL to configure in SePay / Casso:**
  `POST https://<container_app_url>/api/payments/webhooks/transfer`
- **Accepted verification headers** (sent by SePay/Casso/VietQR):
  `Authorization: Apikey <secret>`, `Authorization: Bearer <secret>`, `X-Api-Key: <secret>`, or `X-Signature: <hmac-sha256-hex>`.

---

## 9. Companion GitHub Actions Secrets & Variables

Configure these in **GitHub Repository → Settings → Secrets and variables → Actions** (or in the `staging` environment):

### Repository Secret (Required for all CD workflows)

| Name | How to Create |
| :--- | :--- |
| `AZURE_CREDENTIALS` | `az ad sp create-for-rbac --name "carrental-staging-cd" --role Contributor --scopes "/subscriptions/<SUBSCRIPTION_ID>/resourceGroups/rg-carrental-staging" --sdk-auth` |

Used by:
- [backend-cd-staging.yml](../.github/workflows/backend-cd-staging.yml)
- [frontend-cd-staging.yml](../.github/workflows/frontend-cd-staging.yml)
- [admin-portal-cd-staging.yml](../.github/workflows/admin-portal-cd-staging.yml)

### Repository Variables (Optional, Public `VITE_*` values for `fe/`)

`VITE_*` values are compiled into the public frontend JavaScript bundle, so store them as **Variables** (not Secrets):

| Variable | Default | Purpose |
| :--- | :--- | :--- |
| `VITE_APP_NAME` | `"Vehicle Rental"` | Display app name |
| `VITE_GOOGLE_CLIENT_ID` | `""` | Must match `oauth_google_client_id` in `infra/terraform.tfvars` |
| `VITE_GOONG_API_KEY` | `""` | Goong REST geocoding API key ([Goong Account Portal](https://account.goong.io/)) |
| `VITE_GOONG_MAPTILES_KEY` | `""` | Goong vector map tiles key ([Goong Account Portal](https://account.goong.io/)) |

*(Note: `VITE_API_BASE_URL`, `VITE_ADMIN_PORTAL_URL`, and `VITE_CUSTOMER_APP_URL` are resolved automatically from Azure during the workflow run — you do not need to set them in GitHub.)*

---

## 10. Validate & Apply

```powershell
cd infra
terraform init
terraform validate
terraform plan -var-file="environments/staging.tfvars" -out=tfplan
terraform apply tfplan
```

Confirm `infra/terraform.tfvars` is ignored by Git (`git check-ignore infra/terraform.tfvars` outputs `infra/terraform.tfvars`). See [README.md](./README.md) for remote state bootstrap and post-apply steps.
