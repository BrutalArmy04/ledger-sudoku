resource "azurerm_service_plan" "flex" {
  name                = "asp-ledger-flex"
  resource_group_name = local.platform.resource_group_name
  location            = local.platform.location
  os_type             = "Linux"
  sku_name            = "FC1"
}

resource "azurerm_function_app_flex_consumption" "this" {
  name                      = "func-ledger-${local.platform.suffix}"
  resource_group_name       = local.platform.resource_group_name
  location                  = local.platform.location
  service_plan_id           = azurerm_service_plan.flex.id
  virtual_network_subnet_id = local.platform.subnet_ids["func"]
  https_only                = true

  runtime_name           = "dotnet-isolated"
  runtime_version        = "10.0"
  instance_memory_in_mb  = 2048
  maximum_instance_count = 2

  storage_container_type            = "blobContainer"
  storage_container_endpoint        = local.platform.functions_package_url
  storage_authentication_type       = "UserAssignedIdentity"
  storage_user_assigned_identity_id = local.platform.identities["func"].id

  webdeploy_publish_basic_authentication_enabled = false

  identity {
    type         = "UserAssigned"
    identity_ids = [local.platform.identities["func"].id]
  }
  site_config {
    application_insights_connection_string = local.platform.app_insights_connection_string
  }
  app_settings = {
    AZURE_CLIENT_ID                           = local.platform.identities["func"].client_id
    AzureWebJobsStorage__accountName          = local.platform.functions_storage_name
    AzureWebJobsStorage__credential           = "managedidentity"
    AzureWebJobsStorage__clientId             = local.platform.identities["func"].client_id
    ServiceBus__fullyQualifiedNamespace       = local.platform.servicebus_host
    ServiceBus__credential                    = "managedidentity"
    ServiceBus__clientId                      = local.platform.identities["func"].client_id
    APPLICATIONINSIGHTS_AUTHENTICATION_STRING = "ClientId=${local.platform.identities["func"].client_id};Authorization=AAD"
    BlobStorage__ServiceUri                   = local.platform.app_blob_endpoint
    ConnectionStrings__DefaultConnection      = "${local.sql_connection};User ID=${local.platform.identities["func"].client_id}"
    AZURE_EXPERIMENTAL_ENABLE_ACTIVITY_SOURCE = "true"
    DailyPuzzleSchedule                       = "0 0 0 * * *"
    PuzzleBankSchedule                        = "0 0 * * * *" # every hour
  }
}
