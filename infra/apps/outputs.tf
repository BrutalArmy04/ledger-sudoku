output "api_url" { # GitHub variable API_URL
  value = "https://${azurerm_container_app.api.ingress[0].fqdn}"
}

output "function_app_name" { # GitHub variable FUNCTION_APP_NAME
  value = azurerm_function_app_flex_consumption.this.name
}
