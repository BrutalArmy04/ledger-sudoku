resource "azurerm_user_assigned_identity" "this" {
  for_each            = toset(["api", "func", "migrate", "sqladmin", "gh-plan", "gh-deploy"])
  name                = "id-ledger-${each.key}"
  resource_group_name = azurerm_resource_group.this.name
  location            = azurerm_resource_group.this.location
}

resource "azurerm_federated_identity_credential" "github" {
  for_each = {
    gh-plan   = "repo:BrutalArmy04/ledger-sudoku:ref:refs/heads/azure"
    gh-deploy = "repo:BrutalArmy04/ledger-sudoku:environment:azure-deploy"
  }
  name                      = "github"
  user_assigned_identity_id = azurerm_user_assigned_identity.this[each.key].id
  issuer                    = "https://token.actions.githubusercontent.com"
  audience                  = ["api://AzureADTokenExchange"]
  subject                   = each.value
}
