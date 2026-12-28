resource "azurerm_key_vault" "this" {
  name                          = "kv-ledger-${var.suffix}"
  resource_group_name           = azurerm_resource_group.this.name
  location                      = azurerm_resource_group.this.location
  tenant_id                     = var.tenant_id
  sku_name                      = "standard"
  rbac_authorization_enabled    = true
  soft_delete_retention_days    = 7
  purge_protection_enabled      = false # so the name can be reused after a destroy
  public_network_access_enabled = true  # needed for the subnet rule; the firewall denies the rest
  network_acls {
    default_action             = "Deny"
    bypass                     = "None"
    virtual_network_subnet_ids = [azurerm_subnet.aca.id]
  }
}

ephemeral "random_password" "hmac" {
  length  = 48
  special = false
}

resource "azapi_resource" "hmac" { # management plane, so the vault firewall does not block it
  type      = "Microsoft.KeyVault/vaults/secrets@2023-07-01"
  name      = "hmac-signing-key"
  parent_id = azurerm_key_vault.this.id
  body      = { properties = { contentType = "base64" } }
  sensitive_body = {
    properties = { value = base64encode(ephemeral.random_password.hmac.result) } # 48 bytes; the API needs 32 or more
  }
  sensitive_body_version = { "properties.value" = "1" } # raise it to rotate the key
  response_export_values = []
}
