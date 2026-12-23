locals {
  env_short            = var.environment == "production" ? "prod" : "stg"
  suffix_plain         = lower(var.name_suffix)
  suffix_hyphen        = local.suffix_plain != "" ? "-${local.suffix_plain}" : ""
  resource_prefix      = "${var.project_name}-${var.environment}"
  acr_name             = lower(replace("${var.project_name}${var.environment}${local.suffix_plain}acr", "-", ""))
  postgres_server_name = "${local.resource_prefix}-pgserver${local.suffix_hyphen}"
  key_vault_name       = "${var.project_name}-${local.env_short}-kv${local.suffix_hyphen}"

  redis_enabled = trimspace(var.upstash_redis_connection_string) != ""

  cloudinary_any = (
    trimspace(var.cloudinary_cloud_name) != "" ||
    trimspace(var.cloudinary_api_key) != "" ||
    trimspace(var.cloudinary_api_secret) != ""
  )
  cloudinary_enabled = (
    trimspace(var.cloudinary_cloud_name) != "" &&
    trimspace(var.cloudinary_api_key) != "" &&
    trimspace(var.cloudinary_api_secret) != ""
  )

  oauth_google_client_id_set     = trimspace(var.oauth_google_client_id) != ""
  oauth_google_client_secret_set = trimspace(var.oauth_google_client_secret) != ""
  oauth_google_redirect_uris_set = length(var.oauth_google_allowed_redirect_uris) > 0

  notifications_frontend_base_url_set = trimspace(var.notifications_frontend_base_url) != ""

  frontend_url     = "https://${azurerm_static_web_app.frontend.default_host_name}"
  admin_portal_url = "https://${azurerm_static_web_app.admin_portal.default_host_name}"

  # Apply distinct/compact only to the plan-time-known input variable so concat()
  # preserves a known length and avoids for_each unknown-key errors on first apply.
  cors_allowed_origins_list = concat(
    distinct(compact(var.cors_allowed_origins)),
    [local.frontend_url, local.admin_portal_url]
  )

  effective_notifications_frontend_base_url = (
    local.notifications_frontend_base_url_set
    ? trimspace(var.notifications_frontend_base_url)
    : local.frontend_url
  )

  smtp_host_set         = trimspace(var.notifications_smtp_host) != ""
  smtp_from_address_set = trimspace(var.notifications_smtp_from_address) != ""
  smtp_username_set     = trimspace(var.notifications_smtp_username) != ""
  smtp_password_set     = trimspace(var.notifications_smtp_password) != ""
  smtp_any              = local.smtp_host_set || local.smtp_from_address_set || local.smtp_username_set || local.smtp_password_set
  smtp_enabled          = local.smtp_host_set && local.smtp_from_address_set

  twilio_account_sid_set           = trimspace(var.notifications_twilio_account_sid) != ""
  twilio_auth_token_set            = trimspace(var.notifications_twilio_auth_token) != ""
  twilio_from_number_set           = trimspace(var.notifications_twilio_from_number) != ""
  twilio_messaging_service_sid_set = trimspace(var.notifications_twilio_messaging_service_sid) != ""
  twilio_any                       = local.twilio_account_sid_set || local.twilio_auth_token_set || local.twilio_from_number_set || local.twilio_messaging_service_sid_set
  twilio_enabled                   = local.twilio_account_sid_set && local.twilio_auth_token_set && (local.twilio_from_number_set || local.twilio_messaging_service_sid_set)

  payments_webhook_secret_set = trimspace(var.payments_webhook_secret) != ""

  vnpay_tmn_code_set    = trimspace(var.vnpay_tmn_code) != ""
  vnpay_hash_secret_set = trimspace(var.vnpay_hash_secret) != ""
  vnpay_any             = local.vnpay_tmn_code_set || local.vnpay_hash_secret_set
  vnpay_enabled         = local.vnpay_tmn_code_set && local.vnpay_hash_secret_set

  paypal_client_id_set     = trimspace(var.paypal_client_id) != ""
  paypal_client_secret_set = trimspace(var.paypal_client_secret) != ""
  paypal_webhook_id_set    = trimspace(var.paypal_webhook_id) != ""
  paypal_any               = local.paypal_client_id_set || local.paypal_client_secret_set || local.paypal_webhook_id_set
  paypal_enabled           = local.paypal_client_id_set && local.paypal_client_secret_set

  stripe_secret_key_set      = trimspace(var.stripe_secret_key) != ""
  stripe_publishable_key_set = trimspace(var.stripe_publishable_key) != ""
  stripe_webhook_secret_set  = trimspace(var.stripe_webhook_secret) != ""
  stripe_any                 = local.stripe_secret_key_set || local.stripe_publishable_key_set || local.stripe_webhook_secret_set
  stripe_enabled             = local.stripe_secret_key_set

  transfer_bank_code_set      = trimspace(var.transfer_bank_code) != ""
  transfer_account_number_set = trimspace(var.transfer_account_number) != ""
  transfer_account_name_set   = trimspace(var.transfer_account_name) != ""
  transfer_webhook_secret_set = trimspace(var.transfer_webhook_secret) != ""
  transfer_any                = local.transfer_bank_code_set || local.transfer_account_number_set || local.transfer_account_name_set || local.transfer_webhook_secret_set
  transfer_enabled            = local.transfer_bank_code_set && local.transfer_account_number_set && local.transfer_account_name_set

  common_tags = {
    project     = var.project_name
    environment = var.environment
    managed_by  = "terraform"
  }
}

data "azurerm_client_config" "current" {}

# 1. Resource Group
resource "azurerm_resource_group" "main" {
  name     = "rg-${local.resource_prefix}"
  location = var.location
  tags     = local.common_tags
}

# 2. Azure Container Registry (ACR)
resource "azurerm_container_registry" "acr" {
  name                = local.acr_name
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  sku                 = var.acr_sku
  admin_enabled       = true
  tags                = local.common_tags
}

# 3. PostgreSQL Flexible Server (v17 + PostGIS + btree_gist + uuid-ossp + pg_trgm)
resource "azurerm_postgresql_flexible_server" "postgres" {
  name                          = local.postgres_server_name
  resource_group_name           = azurerm_resource_group.main.name
  location                      = azurerm_resource_group.main.location
  version                       = var.postgres_version
  administrator_login           = var.postgres_admin_username
  administrator_password        = var.postgres_admin_password
  sku_name                      = var.postgres_sku
  storage_mb                    = var.postgres_storage_mb
  backup_retention_days         = var.postgres_backup_retention_days
  geo_redundant_backup_enabled  = var.postgres_geo_redundant_backup_enabled
  zone                          = var.postgres_zone
  public_network_access_enabled = true
  tags                          = local.common_tags

  # Azure auto-assigns an availability zone when var.postgres_zone is null;
  # ignoring drift prevents azurerm from attempting an unsupported in-place zone change.
  lifecycle {
    ignore_changes = [zone]
  }
}

resource "azurerm_postgresql_flexible_server_database" "carrental_db" {
  name      = var.postgres_database_name
  server_id = azurerm_postgresql_flexible_server.postgres.id
  charset   = "UTF8"
  collation = "en_US.utf8"
}

resource "azurerm_postgresql_flexible_server_firewall_rule" "allow_azure" {
  name             = "AllowAzureServices"
  server_id        = azurerm_postgresql_flexible_server.postgres.id
  start_ip_address = "0.0.0.0"
  end_ip_address   = "0.0.0.0"
}

resource "azurerm_postgresql_flexible_server_configuration" "extensions" {
  name      = "azure.extensions"
  server_id = azurerm_postgresql_flexible_server.postgres.id
  value     = "POSTGIS,BTREE_GIST,UUID-OSSP,PG_TRGM"
}

# 4. Log Analytics Workspace
resource "azurerm_log_analytics_workspace" "logs" {
  name                = "${local.resource_prefix}-logs"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  sku                 = "PerGB2018"
  retention_in_days   = var.log_analytics_retention_days
  tags                = local.common_tags
}

# 5. Container Apps Environment
resource "azurerm_container_app_environment" "env" {
  name                       = "${local.resource_prefix}-env"
  resource_group_name        = azurerm_resource_group.main.name
  location                   = azurerm_resource_group.main.location
  log_analytics_workspace_id = azurerm_log_analytics_workspace.logs.id
  tags                       = local.common_tags

  # Azure auto-attaches a default Consumption workload profile that cannot be removed.
  lifecycle {
    ignore_changes = [workload_profile]
  }
}

# 6. Container App (CarRental.Api)
resource "azurerm_container_app" "api" {
  name                         = "${local.resource_prefix}-api"
  container_app_environment_id = azurerm_container_app_environment.env.id
  resource_group_name          = azurerm_resource_group.main.name
  revision_mode                = "Single"
  tags                         = local.common_tags

  # No managed identity: Container Apps Express environments reject
  # System-assigned identities (ExpressSystemAssignedIdentityNotSupported).
  # Secrets are injected via Container App secrets below.

  registry {
    server               = azurerm_container_registry.acr.login_server
    username             = azurerm_container_registry.acr.admin_username
    password_secret_name = "acr-password"
  }

  secret {
    name  = "acr-password"
    value = azurerm_container_registry.acr.admin_password
  }

  secret {
    name  = "db-connection-string"
    value = "Host=${azurerm_postgresql_flexible_server.postgres.fqdn};Port=5432;Database=${var.postgres_database_name};Username=${var.postgres_admin_username};Password=${var.postgres_admin_password};SSL Mode=Require;Trust Server Certificate=true;"
  }

  secret {
    name  = "jwt-signing-key"
    value = var.jwt_signing_key
  }

  dynamic "secret" {
    for_each = local.redis_enabled ? [1] : []
    content {
      name  = "redis-connection-string"
      value = var.upstash_redis_connection_string
    }
  }

  dynamic "secret" {
    for_each = local.cloudinary_enabled ? [1] : []
    content {
      name  = "cloudinary-api-key"
      value = var.cloudinary_api_key
    }
  }

  dynamic "secret" {
    for_each = local.cloudinary_enabled ? [1] : []
    content {
      name  = "cloudinary-api-secret"
      value = var.cloudinary_api_secret
    }
  }

  dynamic "secret" {
    for_each = local.oauth_google_client_secret_set ? [1] : []
    content {
      name  = "oauth-google-client-secret"
      value = var.oauth_google_client_secret
    }
  }

  dynamic "secret" {
    for_each = local.smtp_password_set ? [1] : []
    content {
      name  = "notifications-smtp-password"
      value = var.notifications_smtp_password
    }
  }

  dynamic "secret" {
    for_each = local.twilio_enabled ? [1] : []
    content {
      name  = "notifications-twilio-auth-token"
      value = var.notifications_twilio_auth_token
    }
  }

  dynamic "secret" {
    for_each = local.payments_webhook_secret_set ? [1] : []
    content {
      name  = "payments-webhook-secret"
      value = var.payments_webhook_secret
    }
  }

  dynamic "secret" {
    for_each = local.vnpay_enabled ? [1] : []
    content {
      name  = "vnpay-hash-secret"
      value = var.vnpay_hash_secret
    }
  }

  dynamic "secret" {
    for_each = local.paypal_enabled ? [1] : []
    content {
      name  = "paypal-client-secret"
      value = var.paypal_client_secret
    }
  }

  dynamic "secret" {
    for_each = local.stripe_enabled ? [1] : []
    content {
      name  = "stripe-secret-key"
      value = var.stripe_secret_key
    }
  }

  dynamic "secret" {
    for_each = local.stripe_webhook_secret_set ? [1] : []
    content {
      name  = "stripe-webhook-secret"
      value = var.stripe_webhook_secret
    }
  }

  dynamic "secret" {
    for_each = local.transfer_webhook_secret_set ? [1] : []
    content {
      name  = "transfer-webhook-secret"
      value = var.transfer_webhook_secret
    }
  }

  template {
    min_replicas = var.container_app_min_replicas
    max_replicas = var.container_app_max_replicas

    container {
      name   = "carrental-api"
      image  = var.container_image
      cpu    = var.container_app_cpu
      memory = var.container_app_memory

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = coalesce(var.aspnetcore_environment, var.environment == "production" ? "Production" : "Staging")
      }

      env {
        name  = "ASPNETCORE_URLS"
        value = "http://+:8080"
      }

      env {
        name        = "ConnectionStrings__DefaultConnection"
        secret_name = "db-connection-string"
      }

      dynamic "env" {
        for_each = local.redis_enabled ? [1] : []
        content {
          name        = "ConnectionStrings__Redis"
          secret_name = "redis-connection-string"
        }
      }

      env {
        name  = "Authentication__Jwt__Issuer"
        value = var.jwt_issuer
      }

      env {
        name  = "Authentication__Jwt__Audience"
        value = var.jwt_audience
      }

      env {
        name        = "Authentication__Jwt__SigningKey"
        secret_name = "jwt-signing-key"
      }

      dynamic "env" {
        for_each = local.cloudinary_enabled ? [1] : []
        content {
          name  = "Cloudinary__CloudName"
          value = var.cloudinary_cloud_name
        }
      }

      dynamic "env" {
        for_each = local.cloudinary_enabled ? [1] : []
        content {
          name        = "Cloudinary__ApiKey"
          secret_name = "cloudinary-api-key"
        }
      }

      dynamic "env" {
        for_each = local.cloudinary_enabled ? [1] : []
        content {
          name        = "Cloudinary__ApiSecret"
          secret_name = "cloudinary-api-secret"
        }
      }

      dynamic "env" {
        for_each = { for idx, origin in local.cors_allowed_origins_list : idx => origin }
        content {
          name  = "Cors__AllowedOrigins__${env.key}"
          value = env.value
        }
      }

      # --- OAuth (Google) ---
      dynamic "env" {
        for_each = local.oauth_google_client_id_set ? [1] : []
        content {
          name  = "OAuth__Google__ClientId"
          value = var.oauth_google_client_id
        }
      }

      dynamic "env" {
        for_each = local.oauth_google_client_secret_set ? [1] : []
        content {
          name        = "OAuth__Google__ClientSecret"
          secret_name = "oauth-google-client-secret"
        }
      }

      dynamic "env" {
        for_each = { for idx, uri in var.oauth_google_allowed_redirect_uris : idx => uri }
        content {
          name  = "OAuth__Google__AllowedRedirectUris__${env.key}"
          value = env.value
        }
      }

      # --- Notifications (Frontend URL, SMTP Email, Twilio SMS) ---
      env {
        name  = "Notifications__FrontendBaseUrl"
        value = local.effective_notifications_frontend_base_url
      }

      dynamic "env" {
        for_each = local.smtp_enabled ? [1] : []
        content {
          name  = "Notifications__Smtp__Host"
          value = var.notifications_smtp_host
        }
      }

      dynamic "env" {
        for_each = local.smtp_enabled ? [1] : []
        content {
          name  = "Notifications__Smtp__Port"
          value = tostring(var.notifications_smtp_port)
        }
      }

      dynamic "env" {
        for_each = local.smtp_enabled ? [1] : []
        content {
          name  = "Notifications__Smtp__EnableSsl"
          value = tostring(var.notifications_smtp_enable_ssl)
        }
      }

      dynamic "env" {
        for_each = local.smtp_enabled && local.smtp_username_set ? [1] : []
        content {
          name  = "Notifications__Smtp__Username"
          value = var.notifications_smtp_username
        }
      }

      dynamic "env" {
        for_each = local.smtp_enabled && local.smtp_password_set ? [1] : []
        content {
          name        = "Notifications__Smtp__Password"
          secret_name = "notifications-smtp-password"
        }
      }

      dynamic "env" {
        for_each = local.smtp_enabled ? [1] : []
        content {
          name  = "Notifications__Smtp__FromAddress"
          value = var.notifications_smtp_from_address
        }
      }

      dynamic "env" {
        for_each = local.smtp_enabled ? [1] : []
        content {
          name  = "Notifications__Smtp__FromName"
          value = var.notifications_smtp_from_name
        }
      }

      dynamic "env" {
        for_each = local.smtp_enabled ? [1] : []
        content {
          name  = "Notifications__Smtp__TimeoutSeconds"
          value = tostring(var.notifications_smtp_timeout_seconds)
        }
      }

      dynamic "env" {
        for_each = local.twilio_enabled ? [1] : []
        content {
          name  = "Notifications__Twilio__AccountSid"
          value = var.notifications_twilio_account_sid
        }
      }

      dynamic "env" {
        for_each = local.twilio_enabled ? [1] : []
        content {
          name        = "Notifications__Twilio__AuthToken"
          secret_name = "notifications-twilio-auth-token"
        }
      }

      dynamic "env" {
        for_each = local.twilio_enabled && local.twilio_from_number_set ? [1] : []
        content {
          name  = "Notifications__Twilio__FromNumber"
          value = var.notifications_twilio_from_number
        }
      }

      dynamic "env" {
        for_each = local.twilio_enabled && local.twilio_messaging_service_sid_set ? [1] : []
        content {
          name  = "Notifications__Twilio__MessagingServiceSid"
          value = var.notifications_twilio_messaging_service_sid
        }
      }

      dynamic "env" {
        for_each = local.twilio_enabled ? [1] : []
        content {
          name  = "Notifications__Twilio__BaseUrl"
          value = var.notifications_twilio_base_url
        }
      }

      dynamic "env" {
        for_each = local.twilio_enabled ? [1] : []
        content {
          name  = "Notifications__Twilio__DefaultCountryCode"
          value = var.notifications_twilio_default_country_code
        }
      }

      # --- Payment Gateways ---
      env {
        name  = "Payments__UseMockGateway"
        value = tostring(var.payments_use_mock_gateway)
      }

      dynamic "env" {
        for_each = local.payments_webhook_secret_set ? [1] : []
        content {
          name        = "Payments__WebhookSecret"
          secret_name = "payments-webhook-secret"
        }
      }

      dynamic "env" {
        for_each = local.vnpay_enabled ? [1] : []
        content {
          name  = "Payments__VNPay__TmnCode"
          value = var.vnpay_tmn_code
        }
      }

      dynamic "env" {
        for_each = local.vnpay_enabled ? [1] : []
        content {
          name        = "Payments__VNPay__HashSecret"
          secret_name = "vnpay-hash-secret"
        }
      }

      dynamic "env" {
        for_each = local.vnpay_enabled ? [1] : []
        content {
          name  = "Payments__VNPay__BaseUrl"
          value = var.vnpay_base_url
        }
      }

      dynamic "env" {
        for_each = local.vnpay_enabled ? [1] : []
        content {
          name  = "Payments__VNPay__ApiUrl"
          value = var.vnpay_api_url
        }
      }

      dynamic "env" {
        for_each = local.paypal_enabled ? [1] : []
        content {
          name  = "Payments__PayPal__ClientId"
          value = var.paypal_client_id
        }
      }

      dynamic "env" {
        for_each = local.paypal_enabled ? [1] : []
        content {
          name        = "Payments__PayPal__ClientSecret"
          secret_name = "paypal-client-secret"
        }
      }

      dynamic "env" {
        for_each = local.paypal_enabled && local.paypal_webhook_id_set ? [1] : []
        content {
          name  = "Payments__PayPal__WebhookId"
          value = var.paypal_webhook_id
        }
      }

      dynamic "env" {
        for_each = local.paypal_enabled ? [1] : []
        content {
          name  = "Payments__PayPal__BaseUrl"
          value = var.paypal_base_url
        }
      }

      dynamic "env" {
        for_each = local.paypal_enabled ? [1] : []
        content {
          name  = "Payments__PayPal__Currency"
          value = var.paypal_currency
        }
      }

      dynamic "env" {
        for_each = local.paypal_enabled ? [1] : []
        content {
          name  = "Payments__PayPal__ExchangeRate"
          value = tostring(var.paypal_exchange_rate)
        }
      }

      dynamic "env" {
        for_each = local.stripe_enabled ? [1] : []
        content {
          name        = "Payments__Stripe__SecretKey"
          secret_name = "stripe-secret-key"
        }
      }

      dynamic "env" {
        for_each = local.stripe_enabled && local.stripe_publishable_key_set ? [1] : []
        content {
          name  = "Payments__Stripe__PublishableKey"
          value = var.stripe_publishable_key
        }
      }

      dynamic "env" {
        for_each = local.stripe_enabled && local.stripe_webhook_secret_set ? [1] : []
        content {
          name        = "Payments__Stripe__WebhookSecret"
          secret_name = "stripe-webhook-secret"
        }
      }

      dynamic "env" {
        for_each = local.stripe_enabled ? [1] : []
        content {
          name  = "Payments__Stripe__ApiBaseUrl"
          value = var.stripe_api_base_url
        }
      }

      dynamic "env" {
        for_each = local.stripe_enabled ? [1] : []
        content {
          name  = "Payments__Stripe__Currency"
          value = var.stripe_currency
        }
      }

      dynamic "env" {
        for_each = local.transfer_enabled ? [1] : []
        content {
          name  = "Payments__Transfer__BankCode"
          value = var.transfer_bank_code
        }
      }

      dynamic "env" {
        for_each = local.transfer_enabled ? [1] : []
        content {
          name  = "Payments__Transfer__AccountNumber"
          value = var.transfer_account_number
        }
      }

      dynamic "env" {
        for_each = local.transfer_enabled ? [1] : []
        content {
          name  = "Payments__Transfer__AccountName"
          value = var.transfer_account_name
        }
      }

      dynamic "env" {
        for_each = local.transfer_enabled && local.transfer_webhook_secret_set ? [1] : []
        content {
          name        = "Payments__Transfer__WebhookSecret"
          secret_name = "transfer-webhook-secret"
        }
      }

      dynamic "liveness_probe" {
        for_each = var.enable_health_probes ? [1] : []
        content {
          transport = "HTTP"
          path      = "/health/live"
          port      = 8080
          # The API applies EF migrations (and seeds in Development) before it starts
          # listening, so give cold starts time before restarting the container.
          initial_delay           = 30
          failure_count_threshold = 10
        }
      }

      dynamic "readiness_probe" {
        for_each = var.enable_health_probes ? [1] : []
        content {
          transport = "HTTP"
          path      = "/health/ready"
          port      = 8080
        }
      }
    }

    http_scale_rule {
      name                = "http-scaling"
      concurrent_requests = "50"
    }
  }

  ingress {
    external_enabled = true
    target_port      = 8080
    transport        = "auto"

    traffic_weight {
      percentage      = 100
      latest_revision = true
    }
  }

  lifecycle {
    ignore_changes = [
      template[0].container[0].image,
      workload_profile_name
    ]

    precondition {
      condition     = !local.cloudinary_any || local.cloudinary_enabled
      error_message = "Cloudinary requires cloudinary_cloud_name, cloudinary_api_key, and cloudinary_api_secret to all be set together or all left empty."
    }

    precondition {
      condition     = !((local.oauth_google_client_secret_set || local.oauth_google_redirect_uris_set) && !local.oauth_google_client_id_set)
      error_message = "Google OAuth requires oauth_google_client_id when oauth_google_client_secret or oauth_google_allowed_redirect_uris is set."
    }

    precondition {
      condition     = (!local.smtp_any || local.smtp_enabled) && (!local.smtp_password_set || local.smtp_username_set)
      error_message = "SMTP requires notifications_smtp_host and notifications_smtp_from_address together (and notifications_smtp_username when notifications_smtp_password is set)."
    }

    precondition {
      condition     = !local.twilio_any || local.twilio_enabled
      error_message = "Twilio SMS requires notifications_twilio_account_sid, notifications_twilio_auth_token, and either notifications_twilio_from_number or notifications_twilio_messaging_service_sid."
    }

    precondition {
      condition     = !local.vnpay_any || local.vnpay_enabled
      error_message = "VNPay requires both vnpay_tmn_code and vnpay_hash_secret to be set together or both left empty."
    }

    precondition {
      condition     = !local.paypal_any || local.paypal_enabled
      error_message = "PayPal requires both paypal_client_id and paypal_client_secret to be set together or left empty."
    }

    precondition {
      condition     = !local.stripe_any || local.stripe_enabled
      error_message = "Stripe requires stripe_secret_key when stripe_publishable_key or stripe_webhook_secret is set."
    }

    precondition {
      condition     = !local.transfer_any || local.transfer_enabled
      error_message = "Bank Transfer requires transfer_bank_code, transfer_account_number, and transfer_account_name to all be set together or left empty."
    }
  }
}

# 7. Azure Key Vault (Azure RBAC)
resource "azurerm_key_vault" "vault" {
  name                       = local.key_vault_name
  resource_group_name        = azurerm_resource_group.main.name
  location                   = azurerm_resource_group.main.location
  tenant_id                  = data.azurerm_client_config.current.tenant_id
  sku_name                   = "standard"
  rbac_authorization_enabled = true
  purge_protection_enabled   = var.key_vault_purge_protection_enabled
  soft_delete_retention_days = 7
  tags                       = local.common_tags
}

resource "azurerm_role_assignment" "key_vault_deployer_secrets_officer" {
  scope                = azurerm_key_vault.vault.id
  role_definition_name = "Key Vault Secrets Officer"
  principal_id         = data.azurerm_client_config.current.object_id
}

# 8. Azure Static Web Apps (Customer Frontend & Admin Portal)
resource "azurerm_static_web_app" "frontend" {
  name                = "${local.resource_prefix}-fe"
  resource_group_name = azurerm_resource_group.main.name
  location            = var.static_web_app_location
  sku_tier            = var.static_web_app_sku_tier
  sku_size            = var.static_web_app_sku_tier
  tags                = local.common_tags

  # GitHub Actions (static-web-apps-deploy) stamps repository_url/branch on upload.
  lifecycle {
    ignore_changes = [repository_branch, repository_url]
  }
}

resource "azurerm_static_web_app" "admin_portal" {
  name                = "${local.resource_prefix}-admin"
  resource_group_name = azurerm_resource_group.main.name
  location            = var.static_web_app_location
  sku_tier            = var.static_web_app_sku_tier
  sku_size            = var.static_web_app_sku_tier
  tags                = local.common_tags

  # GitHub Actions (static-web-apps-deploy) stamps repository_url/branch on upload.
  lifecycle {
    ignore_changes = [repository_branch, repository_url]
  }
}
