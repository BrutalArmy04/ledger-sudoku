locals {
  sql_connection = "Server=tcp:${local.platform.sql_server_fqdn},1433;Database=${local.platform.sql_database};Authentication=Active Directory Managed Identity;Encrypt=True;Connect Timeout=30"

  api_settings = merge({
    ASPNETCORE_ENVIRONMENT                    = "Production"
    AZURE_CLIENT_ID                           = local.platform.identities["api"].client_id
    Auth__Mode                                = "Entra"
    Auth__Entra__Authority                    = var.auth.authority # must end in /v2.0
    Auth__Entra__TenantId                     = var.auth.tenant_id
    Auth__Entra__Audience                     = var.auth.audience # GUID of the API registration
    Auth__Entra__RequiredScope                = var.auth.scope    # short name, such as games.access
    ConnectionStrings__DefaultConnection      = "${local.sql_connection};User ID=${local.platform.identities["api"].client_id}"
    Messaging__Provider                       = "ServiceBus"
    ServiceBus__FullyQualifiedNamespace       = local.platform.servicebus_host
    BlobStorage__ServiceUri                   = local.platform.app_blob_endpoint
    Cors__AllowedOrigins__0                   = "https://brutalarmy04.github.io"
    AZURE_EXPERIMENTAL_ENABLE_ACTIVITY_SOURCE = "true" # Service Bus tracing
  }, var.first_daily_date == null ? {} : { DailyPuzzle__FirstDate = var.first_daily_date })
}

resource "azurerm_container_app_environment" "this" {
  name                               = "cae-ledger-prod"
  resource_group_name                = local.platform.resource_group_name
  location                           = local.platform.location
  infrastructure_subnet_id           = local.platform.subnet_ids["aca"]
  infrastructure_resource_group_name = "${local.platform.resource_group_name}-aca-managed"
  logs_destination                   = "azure-monitor" # plus a diagnostic setting; no workspace key
  workload_profile {
    name                  = "Consumption"
    workload_profile_type = "Consumption"
  }
}

resource "azurerm_container_app" "api" {
  name                         = "ca-ledger-api"
  resource_group_name          = local.platform.resource_group_name
  container_app_environment_id = azurerm_container_app_environment.this.id
  revision_mode                = "Single"
  workload_profile_name        = "Consumption"

  identity {
    type         = "UserAssigned"
    identity_ids = [local.platform.identities["api"].id]
  }
  registry {
    server   = local.platform.registry_server
    identity = local.platform.identities["api"].id
  }
  secret {
    name                = "hmac"
    identity            = local.platform.identities["api"].id
    key_vault_secret_id = local.platform.hmac_secret_uri
  }
  ingress {
    external_enabled           = true
    allow_insecure_connections = false
    target_port                = 8080
    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }
  template {
    min_replicas = 0
    max_replicas = 2
    container {
      name   = "api"
      image  = var.api_image # first deploy only, as registry/api@sha256:...
      cpu    = 0.25
      memory = "0.5Gi"
      dynamic "env" {
        for_each = local.api_settings
        content {
          name  = env.key
          value = env.value
        }
      }
      env { # sensitive, so it cannot be part of the for_each above
        name  = "APPLICATIONINSIGHTS_CONNECTION_STRING"
        value = local.platform.app_insights_connection_string
      }
      env {
        name        = "Hmac__SigningKey"
        secret_name = "hmac"
      }
      startup_probe {
        transport = "HTTP"
        port      = 8080
        path      = "/api/health"
      }
      liveness_probe {
        transport = "HTTP"
        port      = 8080
        path      = "/api/health"
      }
      readiness_probe {
        transport = "HTTP"
        port      = 8080
        path      = "/api/health"
      }
    }
  }
  lifecycle { ignore_changes = [template[0].container[0].image] } # the deploy workflow owns it
}

resource "azurerm_monitor_diagnostic_setting" "aca" {
  name                       = "to-log-analytics"
  target_resource_id         = azurerm_container_app_environment.this.id
  log_analytics_workspace_id = local.platform.log_workspace_id
  enabled_log { category = "ContainerAppConsoleLogs" }
  enabled_log { category = "ContainerAppSystemLogs" }
}
