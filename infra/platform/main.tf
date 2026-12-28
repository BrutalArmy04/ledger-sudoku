# The only place that names the group. Everything else refers to this resource.
resource "azurerm_resource_group" "this" {
  name     = "rg-ledger-prod"
  location = "francecentral"
}
