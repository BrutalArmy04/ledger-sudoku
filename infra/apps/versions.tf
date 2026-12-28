terraform {
  required_version = ">= 1.11.0" # write-only arguments
  # Set the account name at init: terraform init -backend-config="storage_account_name=..."
  backend "azurerm" {
    resource_group_name = "rg-ledger-tfstate"
    container_name      = "tfstate"
    key                 = "apps.tfstate"
    use_azuread_auth    = true
  }

  required_providers {
    azurerm = { source = "hashicorp/azurerm", version = "~> 5.16" }
  }
}

provider "azurerm" {
  subscription_id                 = var.subscription_id
  storage_use_azuread             = true
  resource_provider_registrations = "none"
  features {}
}
