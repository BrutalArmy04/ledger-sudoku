resource "azurerm_storage_account" "app" {
  name                            = "stledgerapp${var.suffix}"
  resource_group_name             = azurerm_resource_group.this.name
  location                        = azurerm_resource_group.this.location
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  min_tls_version                 = "TLS1_2"
  shared_access_key_enabled       = false
  allow_nested_items_to_be_public = false
  public_network_access           = "Disabled"
  blob_properties {
    delete_retention_policy { days = 7 }
    container_delete_retention_policy { days = 7 }
  }
}

resource "azurerm_storage_container" "app" {
  for_each           = toset(["puzzles-easy", "puzzles-medium", "puzzles-hard", "puzzles-expert", "puzzles-master", "daily-archive"])
  name               = each.key
  storage_account_id = azurerm_storage_account.app.id # management API, so no data-plane access is needed
}

resource "azurerm_private_endpoint" "blob" {
  name                = "pe-ledger-blob"
  resource_group_name = azurerm_resource_group.this.name
  location            = azurerm_resource_group.this.location
  subnet_id           = azurerm_subnet.pe.id
  private_service_connection {
    name                           = "blob"
    private_connection_resource_id = azurerm_storage_account.app.id
    subresource_names              = ["blob"]
    is_manual_connection           = false
  }
  private_dns_zone_group {
    name                 = "default"
    private_dns_zone_ids = [azurerm_private_dns_zone.this["privatelink.blob.core.windows.net"].id]
  }
}

resource "azurerm_storage_account" "host" { # Functions package, timer locks and host keys
  name                            = "stledgerhost${var.suffix}"
  resource_group_name             = azurerm_resource_group.this.name
  location                        = azurerm_resource_group.this.location
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  min_tls_version                 = "TLS1_2"
  shared_access_key_enabled       = false
  allow_nested_items_to_be_public = false
}

resource "azurerm_storage_container" "deploy" {
  name               = "function-package"
  storage_account_id = azurerm_storage_account.host.id
}

resource "azurerm_servicebus_namespace" "this" {
  name                = "sb-ledger-${var.suffix}"
  resource_group_name = azurerm_resource_group.this.name
  location            = azurerm_resource_group.this.location
  sku                 = "Basic"
  local_auth_enabled  = false
  minimum_tls_version = "1.2"
}

resource "azurerm_servicebus_queue" "results" {
  name               = "game-results"
  namespace_id       = azurerm_servicebus_namespace.this.id
  max_delivery_count = 10
}

resource "azurerm_container_registry" "this" {
  name                = "crledger${var.suffix}"
  resource_group_name = azurerm_resource_group.this.name
  location            = azurerm_resource_group.this.location
  sku                 = "Basic"
  admin_enabled       = false
}
