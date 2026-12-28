resource "azurerm_role_definition" "bus_reader" { # accurate queue length for scaling
  name  = "ledger-servicebus-metadata-reader"
  scope = azurerm_resource_group.this.id
  permissions { actions = ["Microsoft.ServiceBus/namespaces/*/read"] }
}

resource "azurerm_role_definition" "job_runner" {
  name  = "ledger-migrate-runner"
  scope = azurerm_resource_group.this.id
  permissions {
    actions = [
      "Microsoft.App/jobs/read",
      "Microsoft.App/jobs/write",
      "Microsoft.App/jobs/start/action",
      "Microsoft.App/jobs/executions/read",
      "Microsoft.App/jobs/execution/read",
      "Microsoft.App/managedEnvironments/read",
      "Microsoft.App/managedEnvironments/join/action",
    ]
  }
}

resource "azurerm_role_definition" "planner" { # what "terraform plan" reads, and nothing it can change
  name  = "ledger-terraform-planner"
  scope = azurerm_resource_group.this.id
  permissions {
    actions = [
      "*/read",
      "Microsoft.App/containerApps/listSecrets/action",
      "Microsoft.App/jobs/listSecrets/action",
      "Microsoft.OperationalInsights/workspaces/sharedKeys/action",
      "Microsoft.ServiceBus/namespaces/authorizationRules/listKeys/action",
      "Microsoft.Storage/storageAccounts/listKeys/action",
      "Microsoft.Web/sites/config/list/action",
    ]
  }
}

locals {
  bank = [for c in ["easy", "medium", "hard", "expert", "master"] : "puzzles-${c}"]

  # name = [identity, role, scope]
  grants = merge(
    { for c in local.bank : "api-${c}" => ["api", "Storage Blob Data Reader", azurerm_storage_container.app[c].id] },
    { for c in concat(local.bank, ["daily-archive"]) : "func-${c}" => ["func", "Storage Blob Data Contributor", azurerm_storage_container.app[c].id] },
    { for i in ["api", "migrate", "sqladmin"] : "pull-${i}" => [i, "AcrPull", azurerm_container_registry.this.id] },
    { for i in ["api", "func"] : "metrics-${i}" => [i, "Monitoring Metrics Publisher", azurerm_application_insights.this.id] },
    {
      api-send   = ["api", "Azure Service Bus Data Sender", azurerm_servicebus_queue.results.id]
      api-hmac   = ["api", "Key Vault Secrets User", azapi_resource.hmac.id]
      func-recv  = ["func", "Azure Service Bus Data Receiver", azurerm_servicebus_queue.results.id]
      func-host  = ["func", "Storage Blob Data Owner", azurerm_storage_account.host.id]
      func-table = ["func", "Storage Table Data Contributor", azurerm_storage_account.host.id]
      ci-push    = ["gh-deploy", "AcrPush", azurerm_container_registry.this.id]
      ci-as-api  = ["gh-deploy", "Managed Identity Operator", azurerm_user_assigned_identity.this["api"].id]
      ci-as-migr = ["gh-deploy", "Managed Identity Operator", azurerm_user_assigned_identity.this["migrate"].id]
      plan-state = ["gh-plan", "Storage Blob Data Reader", var.state_container_id]
    },
  )
  custom_grants = {
    func-queue  = ["func", azurerm_role_definition.bus_reader, azurerm_servicebus_namespace.this.id]
    plan-reader = ["gh-plan", azurerm_role_definition.planner, azurerm_resource_group.this.id]
  }
}

resource "azurerm_role_assignment" "built_in" {
  for_each             = local.grants
  principal_id         = azurerm_user_assigned_identity.this[each.value[0]].principal_id
  principal_type       = "ServicePrincipal"
  role_definition_name = each.value[1]
  scope                = each.value[2]
}

resource "azurerm_role_assignment" "custom" {
  for_each           = local.custom_grants
  principal_id       = azurerm_user_assigned_identity.this[each.value[0]].principal_id
  principal_type     = "ServicePrincipal"
  role_definition_id = each.value[1].role_definition_resource_id
  scope              = each.value[2]
}
