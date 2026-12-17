variable "project_name" {
  description = "Short lowercase alphanumeric prefix for resources"
  type        = string
  default     = "carrental"

  validation {
    condition     = can(regex("^[a-z0-9]{3,16}$", var.project_name))
    error_message = "project_name must be 3-16 lowercase alphanumeric characters."
  }
}

variable "environment" {
  description = "Deployment environment ('staging' or 'production')"
  type        = string
  default     = "staging"

  validation {
    condition     = contains(["staging", "production"], var.environment)
    error_message = "Environment must be 'staging' or 'production'."
  }
}

variable "location" {
  description = "Azure region for all resources"
  type        = string
  default     = "southeastasia"
}

variable "name_suffix" {
  description = "Optional lowercase alphanumeric suffix to ensure global uniqueness for ACR, PostgreSQL, and Key Vault"
  type        = string
  default     = ""

  validation {
    condition     = can(regex("^([a-z0-9]{1,6})?$", var.name_suffix))
    error_message = "name_suffix must be empty or 1-6 lowercase alphanumeric characters."
  }
}

variable "azure_subscription_id" {
  description = "Target Azure Subscription ID"
  type        = string
  sensitive   = true
}

# --- Container Registry ---
variable "acr_sku" {
  description = "Azure Container Registry SKU"
  type        = string
  default     = "Basic"

  validation {
    condition     = contains(["Basic", "Standard", "Premium"], var.acr_sku)
    error_message = "acr_sku must be 'Basic', 'Standard', or 'Premium'."
  }
}

# --- PostgreSQL Flexible Server ---
variable "postgres_admin_username" {
  description = "PostgreSQL administrator login"
  type        = string
  default     = "pgadmin"
}

variable "postgres_admin_password" {
  description = "PostgreSQL administrator password"
  type        = string
  sensitive   = true

  validation {
    condition     = length(var.postgres_admin_password) >= 12
    error_message = "PostgreSQL admin password must be at least 12 characters."
  }
}

variable "postgres_sku" {
  description = "PostgreSQL Flexible Server SKU"
  type        = string
  default     = "B_Standard_B1ms"
}

variable "postgres_storage_mb" {
  description = "PostgreSQL storage size in MB"
  type        = number
  default     = 32768
}

variable "postgres_version" {
  description = "PostgreSQL major version"
  type        = string
  default     = "17"
}

variable "postgres_backup_retention_days" {
  description = "Automated backup retention period in days"
  type        = number
  default     = 7
}

variable "postgres_geo_redundant_backup_enabled" {
  description = "Enable geo-redundant backups for PostgreSQL Flexible Server"
  type        = bool
  default     = false
}

variable "postgres_zone" {
  description = "Optional availability zone for PostgreSQL Flexible Server (null lets Azure choose)"
  type        = string
  default     = null
}

variable "postgres_database_name" {
  description = "Application database name on PostgreSQL Flexible Server"
  type        = string
  default     = "carrental"
}

# --- JWT Authentication (Required by UsersModule.AddUsersAuthentication) ---
variable "jwt_signing_key" {
  description = "Symmetric signing key for JWT tokens (must be >= 32 characters)"
  type        = string
  sensitive   = true

  validation {
    condition     = length(var.jwt_signing_key) >= 32
    error_message = "UsersModule requires Authentication:Jwt:SigningKey to be at least 32 characters."
  }
}

variable "jwt_issuer" {
  description = "JWT Token Issuer"
  type        = string
  default     = "CarRental.Api"
}

variable "jwt_audience" {
  description = "JWT Token Audience"
  type        = string
  default     = "CarRental.Client"
}

# --- External Services (Upstash Redis, Cloudinary, CORS) ---
variable "upstash_redis_connection_string" {
  description = "Upstash Redis TLS connection string (StackExchange.Redis format). Leave empty to use in-memory fallback."
  type        = string
  sensitive   = true
  default     = ""
}

variable "cloudinary_cloud_name" {
  description = "Cloudinary cloud name for vehicle images and KYC documents"
  type        = string
  default     = ""
}

variable "cloudinary_api_key" {
  description = "Cloudinary API key"
  type        = string
  sensitive   = true
  default     = ""
}

variable "cloudinary_api_secret" {
  description = "Cloudinary API secret"
  type        = string
  sensitive   = true
  default     = ""
}

variable "cors_allowed_origins" {
  description = "Additional frontend origins allowed by CORS policy (the provisioned customer frontend and admin portal Static Web App URLs are appended automatically)"
  type        = list(string)
  default     = ["http://localhost:3000", "http://localhost:3001"]
}

# --- Container App Sizing & Probes ---
variable "container_image" {
  description = "Initial container image used during first Terraform apply (subsequent deploys are ignored via lifecycle)"
  type        = string
  default     = "mcr.microsoft.com/k8se/quickstart:latest"
}

variable "aspnetcore_environment" {
  description = "Optional ASPNETCORE_ENVIRONMENT override (e.g. 'Development' to expose Scalar). Null derives it from var.environment."
  type        = string
  default     = null

  validation {
    condition     = var.aspnetcore_environment == null || contains(["Development", "Staging", "Production"], coalesce(var.aspnetcore_environment, "Staging"))
    error_message = "aspnetcore_environment must be null, 'Development', 'Staging', or 'Production'."
  }
}

variable "container_app_cpu" {
  description = "vCPU allocation for CarRental.Api container"
  type        = number
  default     = 0.5
}

variable "container_app_memory" {
  description = "Memory allocation for CarRental.Api container"
  type        = string
  default     = "1Gi"
}

variable "container_app_min_replicas" {
  description = "Minimum replica count (0 enables scale-to-zero in staging)"
  type        = number
  default     = 0
}

variable "container_app_max_replicas" {
  description = "Maximum replica count"
  type        = number
  default     = 3
}

variable "enable_health_probes" {
  description = "Enable HTTP /health liveness and readiness probes (enable after deploying an image that serves /health)"
  type        = bool
  default     = false
}

# --- Observability & Key Vault ---
variable "log_analytics_retention_days" {
  description = "Log Analytics workspace retention in days"
  type        = number
  default     = 30
}

variable "key_vault_purge_protection_enabled" {
  description = "Enable purge protection on Azure Key Vault"
  type        = bool
  default     = false
}

# --- OAuth (Google) ---
variable "oauth_google_client_id" {
  description = "Google OAuth 2.0 Client ID (required to enable Google sign-in)"
  type        = string
  default     = ""
}

variable "oauth_google_client_secret" {
  description = "Google OAuth 2.0 Client Secret (required for authorization code exchange flow)"
  type        = string
  sensitive   = true
  default     = ""
}

variable "oauth_google_allowed_redirect_uris" {
  description = "Allowed redirect URIs for Google OAuth authorization code flow (e.g., https://app.example.com/auth/google/callback)"
  type        = list(string)
  default     = []
}

# --- Notifications (Frontend URL, SMTP Email, Twilio SMS) ---
variable "notifications_frontend_base_url" {
  description = "Frontend base URL used in email verification and password reset links (defaults to the provisioned customer frontend Static Web App URL if left empty)"
  type        = string
  default     = ""
}

variable "notifications_smtp_host" {
  description = "SMTP server hostname for email notifications and transactional emails"
  type        = string
  default     = ""
}

variable "notifications_smtp_port" {
  description = "SMTP server port"
  type        = number
  default     = 587

  validation {
    condition     = var.notifications_smtp_port >= 1 && var.notifications_smtp_port <= 65535
    error_message = "notifications_smtp_port must be between 1 and 65535."
  }
}

variable "notifications_smtp_enable_ssl" {
  description = "Enable SSL/TLS for SMTP connections"
  type        = bool
  default     = true
}

variable "notifications_smtp_username" {
  description = "SMTP authentication username"
  type        = string
  default     = ""
}

variable "notifications_smtp_password" {
  description = "SMTP authentication password or app password"
  type        = string
  sensitive   = true
  default     = ""
}

variable "notifications_smtp_from_address" {
  description = "Sender email address for SMTP emails"
  type        = string
  default     = ""
}

variable "notifications_smtp_from_name" {
  description = "Sender display name for SMTP emails"
  type        = string
  default     = "CarRental"
}

variable "notifications_smtp_timeout_seconds" {
  description = "SMTP client timeout in seconds (clamped to 5-120 in app)"
  type        = number
  default     = 30

  validation {
    condition     = var.notifications_smtp_timeout_seconds >= 5 && var.notifications_smtp_timeout_seconds <= 120
    error_message = "notifications_smtp_timeout_seconds must be between 5 and 120."
  }
}

variable "notifications_twilio_account_sid" {
  description = "Twilio Account SID for SMS notifications"
  type        = string
  default     = ""
}

variable "notifications_twilio_auth_token" {
  description = "Twilio Auth Token for SMS notifications"
  type        = string
  sensitive   = true
  default     = ""
}

variable "notifications_twilio_from_number" {
  description = "Twilio sender phone number (E.164 format); required unless notifications_twilio_messaging_service_sid is set"
  type        = string
  default     = ""
}

variable "notifications_twilio_messaging_service_sid" {
  description = "Twilio Messaging Service SID (alternative to notifications_twilio_from_number)"
  type        = string
  default     = ""
}

variable "notifications_twilio_base_url" {
  description = "Twilio API base URL"
  type        = string
  default     = "https://api.twilio.com"
}

variable "notifications_twilio_default_country_code" {
  description = "Default country dialing prefix for normalizing local phone numbers"
  type        = string
  default     = "+84"
}

# --- Payment Gateways ---
variable "payments_use_mock_gateway" {
  description = "Use MockPaymentGateway instead of real payment gateways (set false when testing/using real gateways even in Development mode)"
  type        = bool
  default     = false
}

variable "payments_webhook_secret" {
  description = "Optional shared secret for unified/mock payment webhook signature verification"
  type        = string
  sensitive   = true
  default     = ""
}

variable "vnpay_tmn_code" {
  description = "VNPay Merchant Terminal Code (vnp_TmnCode)"
  type        = string
  default     = ""
}

variable "vnpay_hash_secret" {
  description = "VNPay HMAC-SHA512 Hash Secret"
  type        = string
  sensitive   = true
  default     = ""
}

variable "vnpay_base_url" {
  description = "VNPay payment checkout URL"
  type        = string
  default     = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html"
}

variable "vnpay_api_url" {
  description = "VNPay merchant API URL (used for refunds)"
  type        = string
  default     = "https://sandbox.vnpayment.vn/merchant_webapi/api/transaction"
}

variable "paypal_client_id" {
  description = "PayPal REST API Client ID"
  type        = string
  default     = ""
}

variable "paypal_client_secret" {
  description = "PayPal REST API Client Secret"
  type        = string
  sensitive   = true
  default     = ""
}

variable "paypal_webhook_id" {
  description = "PayPal Webhook ID for webhook signature verification"
  type        = string
  default     = ""
}

variable "paypal_base_url" {
  description = "PayPal API base URL (sandbox: https://api-m.sandbox.paypal.com, live: https://api-m.paypal.com)"
  type        = string
  default     = "https://api-m.sandbox.paypal.com"
}

variable "paypal_currency" {
  description = "PayPal checkout currency code"
  type        = string
  default     = "USD"
}

variable "paypal_exchange_rate" {
  description = "VND to PayPal currency exchange rate (must be > 0)"
  type        = number
  default     = 25000

  validation {
    condition     = var.paypal_exchange_rate > 0
    error_message = "paypal_exchange_rate must be greater than 0."
  }
}

variable "stripe_secret_key" {
  description = "Stripe Secret API key (sk_test_... or sk_live_...)"
  type        = string
  sensitive   = true
  default     = ""
}

variable "stripe_publishable_key" {
  description = "Optional Stripe Publishable key"
  type        = string
  default     = ""
}

variable "stripe_webhook_secret" {
  description = "Stripe Webhook signing secret (whsec_...)"
  type        = string
  sensitive   = true
  default     = ""
}

variable "stripe_api_base_url" {
  description = "Stripe API base URL"
  type        = string
  default     = "https://api.stripe.com"
}

variable "stripe_currency" {
  description = "Stripe checkout currency code"
  type        = string
  default     = "vnd"
}

variable "transfer_bank_code" {
  description = "VietQR Bank BIN / code (e.g., VCB, MB, TCB)"
  type        = string
  default     = ""
}

variable "transfer_account_number" {
  description = "Destination bank account number for VietQR transfers"
  type        = string
  default     = ""
}

variable "transfer_account_name" {
  description = "Destination bank account holder name for VietQR transfers"
  type        = string
  default     = ""
}

variable "transfer_webhook_secret" {
  description = "Shared secret / API key for bank transfer webhook verification (SePay/Casso/VietQR)"
  type        = string
  sensitive   = true
  default     = ""
}

# --- Azure Static Web Apps (Frontends) ---
variable "static_web_app_location" {
  description = "Azure region for Azure Static Web Apps (southeastasia is not supported by Static Web Apps; use eastasia, westeurope, eastus2, centralus, or westus2)"
  type        = string
  default     = "eastasia"

  validation {
    condition     = contains(["eastasia", "westeurope", "eastus2", "centralus", "westus2"], var.static_web_app_location)
    error_message = "static_web_app_location must be one of: eastasia, westeurope, eastus2, centralus, westus2."
  }
}

variable "static_web_app_sku_tier" {
  description = "SKU tier and size for Azure Static Web Apps ('Free' or 'Standard')"
  type        = string
  default     = "Free"

  validation {
    condition     = contains(["Free", "Standard"], var.static_web_app_sku_tier)
    error_message = "static_web_app_sku_tier must be 'Free' or 'Standard'."
  }
}
