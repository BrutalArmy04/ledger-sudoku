# Read by the apps stack.
output "suffix" {
  value = var.suffix
}

output "resource_group_name" {
  value = azurerm_resource_group.this.name
}

output "resource_group_id" {
  value = azurerm_resource_group.this.id
}

output "github_client_ids" { # GitHub secrets AZURE_PLAN_CLIENT_ID and AZURE_DEPLOY_CLIENT_ID
  value = { for key in ["gh-plan", "gh-deploy"] : key => azurerm_user_assigned_identity.this[key].client_id }
}

output "location" {
  value = azurerm_resource_group.this.location
}

output "subnet_ids" {
  value = {
    aca  = azurerm_subnet.aca.id
    func = azurerm_subnet.func.id
  }
}

output "identities" {
  value = { for key, identity in azurerm_user_assigned_identity.this : key => {
    id           = identity.id
    client_id    = identity.client_id
    principal_id = identity.principal_id
  } }
}

output "registry_name" { # GitHub variable ACR_NAME
  value = azurerm_container_registry.this.name
}

output "registry_server" {
  value = azurerm_container_registry.this.login_server
}

output "sql_server_fqdn" {
  value = azurerm_mssql_server.this.fully_qualified_domain_name
}

output "sql_database" {
  value = azapi_resource.db.name
}

output "servicebus_host" {
  value = "${azurerm_servicebus_namespace.this.name}.servicebus.windows.net"
}

output "app_blob_endpoint" {
  value = azurerm_storage_account.app.primary_blob_endpoint
}

output "functions_storage_name" {
  value = azurerm_storage_account.host.name
}

output "functions_package_url" {
  value = "${azurerm_storage_account.host.primary_blob_endpoint}${azurerm_storage_container.deploy.name}"
}

output "hmac_secret_uri" { # only the address; the key itself is never in the state
  value = "${azurerm_key_vault.this.vault_uri}secrets/${azapi_resource.hmac.name}"
}

output "app_insights_id" {
  value = azurerm_application_insights.this.id
}

output "app_insights_connection_string" {
  value     = azurerm_application_insights.this.connection_string
  sensitive = true
}

output "log_workspace_id" {
  value = azurerm_log_analytics_workspace.this.id
}

output "action_group_id" {
  value = azurerm_monitor_action_group.mail.id
}

output "job_runner_role_id" {
  value = azurerm_role_definition.job_runner.role_definition_resource_id
}
