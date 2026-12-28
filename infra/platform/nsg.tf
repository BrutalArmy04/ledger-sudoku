locals {
  # name = [priority, direction, access, protocol, source, destination, ports]
  nsg_rules = {
    aca = {
      in-lb        = [100, "Inbound", "Allow", "Tcp", "AzureLoadBalancer", local.aca, ["30000-32767"]]
      in-web       = [105, "Inbound", "Allow", "Tcp", "Internet", local.aca, ["80", "443", "31080", "31443"]]
      in-self      = [110, "Inbound", "Allow", "*", local.aca, local.aca, ["*"]]
      in-deny      = [4000, "Inbound", "Deny", "*", "*", "*", ["*"]]
      out-self     = [100, "Outbound", "Allow", "*", local.aca, local.aca, ["*"]]
      out-sql      = [110, "Outbound", "Allow", "Tcp", local.aca, local.pe, ["1433-65535"]]
      out-blob     = [120, "Outbound", "Allow", "Tcp", local.aca, local.pe, ["443"]]
      out-mcr      = [130, "Outbound", "Allow", "Tcp", local.aca, "MicrosoftContainerRegistry", ["443"]]
      out-afd      = [140, "Outbound", "Allow", "Tcp", local.aca, "AzureFrontDoor.FirstParty", ["443"]]
      out-acr      = [150, "Outbound", "Allow", "Tcp", local.aca, "AzureContainerRegistry", ["443"]]
      out-acr-data = [160, "Outbound", "Allow", "Tcp", local.aca, "Storage.FranceCentral", ["443"]]
      out-entra    = [170, "Outbound", "Allow", "Tcp", local.aca, "AzureActiveDirectory", ["443"]]
      out-monitor  = [180, "Outbound", "Allow", "Tcp", local.aca, "AzureMonitor", ["443"]]
      out-kv       = [190, "Outbound", "Allow", "Tcp", local.aca, "AzureKeyVault.FranceCentral", ["443"]]
      out-bus      = [200, "Outbound", "Allow", "Tcp", local.aca, "ServiceBus", ["443", "5671-5672"]]
      out-dns      = [220, "Outbound", "Allow", "*", local.aca, "168.63.129.16", ["53"]]
      out-deny     = [4000, "Outbound", "Deny", "*", "*", "*", ["*"]]
    }
    func = { # inbound rules do not apply to VNet integration
      out-self    = [100, "Outbound", "Allow", "*", local.func, local.func, ["*"]]
      out-sql     = [110, "Outbound", "Allow", "Tcp", local.func, local.pe, ["1433-65535"]]
      out-blob    = [120, "Outbound", "Allow", "Tcp", local.func, local.pe, ["443"]]
      out-storage = [130, "Outbound", "Allow", "Tcp", local.func, "Storage.FranceCentral", ["443"]]
      out-entra   = [140, "Outbound", "Allow", "Tcp", local.func, "AzureActiveDirectory", ["443"]]
      out-monitor = [150, "Outbound", "Allow", "Tcp", local.func, "AzureMonitor", ["443"]]
      out-dns     = [170, "Outbound", "Allow", "*", local.func, "168.63.129.16", ["53"]]
      out-bus     = [160, "Outbound", "Allow", "Tcp", local.func, "ServiceBus", ["443", "5671-5672"]]
      out-deny    = [4000, "Outbound", "Deny", "*", "*", "*", ["*"]]
    }
    pe = {
      in-aca-sql   = [100, "Inbound", "Allow", "Tcp", local.aca, local.pe, ["1433-65535"]]
      in-func-sql  = [110, "Inbound", "Allow", "Tcp", local.func, local.pe, ["1433-65535"]]
      in-aca-blob  = [120, "Inbound", "Allow", "Tcp", local.aca, local.pe, ["443"]]
      in-func-blob = [130, "Inbound", "Allow", "Tcp", local.func, local.pe, ["443"]]
      in-deny      = [4000, "Inbound", "Deny", "*", "*", "*", ["*"]]
      out-deny     = [4000, "Outbound", "Deny", "*", "*", "*", ["*"]]
    }
  }
}

resource "azurerm_network_security_group" "this" {
  for_each            = local.nsg_rules
  name                = "nsg-ledger-${each.key}"
  resource_group_name = azurerm_resource_group.this.name
  location            = azurerm_resource_group.this.location
  dynamic "security_rule" {
    for_each = each.value
    iterator = r
    content {
      name                       = r.key
      priority                   = r.value[0]
      direction                  = r.value[1]
      access                     = r.value[2]
      protocol                   = r.value[3]
      source_address_prefix      = r.value[4]
      source_port_range          = "*"
      destination_address_prefix = r.value[5]
      destination_port_range     = length(r.value[6]) == 1 ? r.value[6][0] : null
      destination_port_ranges    = length(r.value[6]) > 1 ? r.value[6] : null
    }
  }
}

resource "azurerm_subnet_network_security_group_association" "this" {
  for_each = {
    aca  = azurerm_subnet.aca.id
    func = azurerm_subnet.func.id
    pe   = azurerm_subnet.pe.id
  }
  subnet_id                 = each.value
  network_security_group_id = azurerm_network_security_group.this[each.key].id
}
