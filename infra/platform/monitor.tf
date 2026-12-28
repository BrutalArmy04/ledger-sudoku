resource "azurerm_log_analytics_workspace" "this" {
  name                         = "log-ledger-prod"
  resource_group_name          = azurerm_resource_group.this.name
  location                     = azurerm_resource_group.this.location
  sku                          = "PerGB2018"
  retention_in_days            = 30
  local_authentication_enabled = false
  daily_quota_gb               = 0.1 # about 3 GB a month, inside the free 5 GB
}

resource "azurerm_application_insights" "this" {
  name                         = "appi-ledger-prod"
  resource_group_name          = azurerm_resource_group.this.name
  location                     = azurerm_resource_group.this.location
  application_type             = "web"
  workspace_id                 = azurerm_log_analytics_workspace.this.id
  daily_data_cap_in_gb         = 0.1
  local_authentication_enabled = false # Entra only
}
