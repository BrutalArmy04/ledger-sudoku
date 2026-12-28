locals {
  # name = [identity, role, scope]
  grants = {
    ci-api      = ["gh-deploy", "Container Apps Contributor", azurerm_container_app.api.id]
    ci-function = ["gh-deploy", "Website Contributor", azurerm_function_app_flex_consumption.this.id]
  }
  custom_grants = {
    ci-job     = ["gh-deploy", local.platform.job_runner_role_id, azurerm_container_app_job.migrate.id]
    ci-job-env = ["gh-deploy", local.platform.job_runner_role_id, azurerm_container_app_environment.this.id]
  }
}

resource "azurerm_role_assignment" "built_in" {
  for_each             = local.grants
  principal_id         = local.platform.identities[each.value[0]].principal_id
  principal_type       = "ServicePrincipal"
  role_definition_name = each.value[1]
  scope                = each.value[2]
}

resource "azurerm_role_assignment" "custom" {
  for_each           = local.custom_grants
  principal_id       = local.platform.identities[each.value[0]].principal_id
  principal_type     = "ServicePrincipal"
  role_definition_id = each.value[1]
  scope              = each.value[2]
}
