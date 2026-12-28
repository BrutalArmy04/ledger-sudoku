resource "azurerm_mssql_server" "this" {
  name                          = "sql-ledger-${var.suffix}"
  resource_group_name           = azurerm_resource_group.this.name
  location                      = azurerm_resource_group.this.location
  version                       = "12.0"
  minimum_tls_version           = "1.2"
  connection_policy             = "Redirect" # the docs say not to use Default with a private endpoint
  public_network_access_enabled = false
  azuread_administrator {
    login_username              = azurerm_user_assigned_identity.this["sqladmin"].name
    object_id                   = azurerm_user_assigned_identity.this["sqladmin"].principal_id
    tenant_id                   = var.tenant_id
    azuread_authentication_only = true
  }
}

resource "azapi_resource" "db" { # azurerm has no free-offer arguments
  type      = "Microsoft.Sql/servers/databases@2023-08-01"
  name      = "sqldb-ledger"
  parent_id = azurerm_mssql_server.this.id
  location  = azurerm_resource_group.this.location
  body = {
    sku = { name = "GP_S_Gen5", tier = "GeneralPurpose", family = "Gen5", capacity = 2 }
    properties = {
      createMode                       = "Default"
      useFreeLimit                     = true
      freeLimitExhaustionBehavior      = "AutoPause"
      autoPauseDelay                   = 15
      minCapacity                      = 0.5
      maxSizeBytes                     = 34359738368
      requestedBackupStorageRedundancy = "Local"
    }
  }
  lifecycle { prevent_destroy = true }
}

resource "azurerm_private_endpoint" "sql" {
  name                = "pe-ledger-sql"
  resource_group_name = azurerm_resource_group.this.name
  location            = azurerm_resource_group.this.location
  subnet_id           = azurerm_subnet.pe.id
  private_service_connection {
    name                           = "sql"
    private_connection_resource_id = azurerm_mssql_server.this.id
    subresource_names              = ["sqlServer"]
    is_manual_connection           = false
  }
  private_dns_zone_group {
    name                 = "default"
    private_dns_zone_ids = [azurerm_private_dns_zone.this["privatelink.database.windows.net"].id]
  }
}
