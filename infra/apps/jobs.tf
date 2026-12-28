locals {
  jobs = {
    migrate = { image = var.migrations_image, env = { ConnectionStrings__DefaultConnection = "${local.sql_connection};User ID=${local.platform.identities["migrate"].client_id}" } }
    sqladmin = { image = var.sqladmin_image, env = {
      SQL_SERVER        = local.platform.sql_server_fqdn
      SQL_DATABASE      = local.platform.sql_database
      ADMIN_CLIENT_ID   = local.platform.identities["sqladmin"].client_id
      API_CLIENT_ID     = local.platform.identities["api"].client_id
      FUNC_CLIENT_ID    = local.platform.identities["func"].client_id
      MIGRATE_CLIENT_ID = local.platform.identities["migrate"].client_id
    } }
  }
}

resource "azurerm_container_app_job" "migrate" {
  name                         = "caj-ledger-migrate"
  resource_group_name          = local.platform.resource_group_name
  location                     = local.platform.location
  container_app_environment_id = azurerm_container_app_environment.this.id
  workload_profile_name        = "Consumption"
  replica_timeout_in_seconds   = 600
  replica_retry_limit          = 3 # the first try may only wake the database
  manual_trigger_config {
    parallelism              = 1
    replica_completion_count = 1
  }
  identity {
    type         = "UserAssigned"
    identity_ids = [local.platform.identities["migrate"].id]
  }
  registry {
    server   = local.platform.registry_server
    identity = local.platform.identities["migrate"].id
  }
  template {
    container {
      name   = "migrate"
      image  = local.jobs.migrate.image
      cpu    = 0.5
      memory = "1Gi"
      dynamic "env" {
        for_each = local.jobs.migrate.env
        content {
          name  = env.key
          value = env.value
        }
      }
    }
  }
  lifecycle { ignore_changes = [template[0].container[0].image] } # the pipeline owns it
}

resource "azurerm_container_app_job" "sqladmin" {
  name                         = "caj-ledger-sqladmin"
  resource_group_name          = local.platform.resource_group_name
  location                     = local.platform.location
  container_app_environment_id = azurerm_container_app_environment.this.id
  workload_profile_name        = "Consumption"
  replica_timeout_in_seconds   = 600
  replica_retry_limit          = 3 # the first try may only wake the database
  manual_trigger_config {
    parallelism              = 1
    replica_completion_count = 1
  }
  identity {
    type         = "UserAssigned"
    identity_ids = [local.platform.identities["sqladmin"].id]
  }
  registry {
    server   = local.platform.registry_server
    identity = local.platform.identities["sqladmin"].id
  }
  template {
    container {
      name   = "sqladmin"
      image  = local.jobs.sqladmin.image
      cpu    = 0.5
      memory = "1Gi"
      dynamic "env" {
        for_each = local.jobs.sqladmin.env
        content {
          name  = env.key
          value = env.value
        }
      }
    }
  }
}
