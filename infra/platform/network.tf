locals {
  # Used by the subnets and by the NSG rules.
  aca  = "10.10.0.0/26"
  func = "10.10.0.64/26"
  pe   = "10.10.0.128/27"
}

resource "azurerm_virtual_network" "this" {
  name                = "vnet-ledger-prod"
  resource_group_name = azurerm_resource_group.this.name
  location            = azurerm_resource_group.this.location
  address_space       = ["10.10.0.0/16"]
}

resource "azurerm_subnet" "aca" {
  name                 = "snet-aca"
  resource_group_name  = azurerm_resource_group.this.name
  virtual_network_name = azurerm_virtual_network.this.name
  address_prefixes     = [local.aca]
  service_endpoint {
    service = "Microsoft.KeyVault" # lets the API read the signing key
  }
  delegation {
    name = "aca"
    service_delegation {
      name    = "Microsoft.App/environments"
      actions = ["Microsoft.Network/virtualNetworks/subnets/join/action"]
    }
  }
}

resource "azurerm_subnet" "func" { # no service endpoints: Flex does not allow them
  name                 = "snet-func"
  resource_group_name  = azurerm_resource_group.this.name
  virtual_network_name = azurerm_virtual_network.this.name
  address_prefixes     = [local.func]
  delegation {
    name = "flex"
    service_delegation {
      name    = "Microsoft.App/environments"
      actions = ["Microsoft.Network/virtualNetworks/subnets/join/action"]
    }
  }
}

resource "azurerm_subnet" "pe" {
  name                              = "snet-pe"
  resource_group_name               = azurerm_resource_group.this.name
  virtual_network_name              = azurerm_virtual_network.this.name
  address_prefixes                  = [local.pe]
  private_endpoint_network_policies = "NetworkSecurityGroupEnabled" # default is Disabled: NSG ignored
  default_outbound_access_enabled   = false
}

resource "azurerm_private_dns_zone" "this" {
  for_each            = toset(["privatelink.database.windows.net", "privatelink.blob.core.windows.net"])
  name                = each.key
  resource_group_name = azurerm_resource_group.this.name
}

resource "azurerm_private_dns_zone_virtual_network_link" "this" {
  for_each            = azurerm_private_dns_zone.this
  name                = "link-ledger"
  private_dns_zone_id = each.value.id
  virtual_network_id  = azurerm_virtual_network.this.id
  resolution_policy   = "NxDomainRedirect" # unknown names fall back to public DNS
}
