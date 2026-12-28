terraform {
  required_version = ">= 1.11.0" # write-only arguments
  # Set the account name at init: terraform init -backend-config="storage_account_name=..."
  backend "azurerm" {
    resource_group_name = "rg-ledger-tfstate"
    container_name      = "tfstate"
    key                 = "platform.tfstate"
    use_azuread_auth    = true
  }

  required_providers {
    azurerm = { source = "hashicorp/azurerm", version = "~> 5.16" }
    azapi   = { source = "Azure/azapi", version = "~> 2.14" }
    random  = { source = "hashicorp/random", version = "~> 3.7" }
  }
}

provider "azurerm" {
  subscription_id                 = var.subscription_id
  storage_use_azuread             = true
  resource_provider_registrations = "none"
  features {
    application_insights { disable_generated_rule = true }
    key_vault { purge_soft_delete_on_destroy = true }
    log_analytics_workspace { permanently_delete_on_destroy = true }
    storage { data_plane_available = false } # app storage has no public endpoint
  }
}
