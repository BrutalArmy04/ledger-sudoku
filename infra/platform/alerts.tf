resource "azurerm_monitor_action_group" "mail" {
  name                = "ag-ledger"
  resource_group_name = azurerm_resource_group.this.name
  short_name          = "ledger"
  email_receiver {
    name          = "owner"
    email_address = var.alert_email
  }
}

resource "azurerm_monitor_metric_alert" "dead_letters" {
  name                = "dead-lettered-results"
  resource_group_name = azurerm_resource_group.this.name
  scopes              = [azurerm_servicebus_namespace.this.id]
  frequency           = "PT5M"
  window_size         = "PT5M"
  severity            = 2
  criteria {
    metric_namespace = "Microsoft.ServiceBus/namespaces"
    metric_name      = "DeadletteredMessages"
    aggregation      = "Maximum"
    operator         = "GreaterThan"
    threshold        = 0
    dimension {
      name     = "EntityName"
      operator = "Include"
      values   = [azurerm_servicebus_queue.results.name]
    }
  }
  action { action_group_id = azurerm_monitor_action_group.mail.id }
}

locals {
  log_alerts = {
    log-cap-reached = {
      scope    = azurerm_log_analytics_workspace.this.id
      operator = "GreaterThanOrEqual"
      limit    = 1
      query    = "_LogOperation | where Category =~ 'Ingestion' | where Detail contains 'OverQuota' | summarize n = count()"
      window   = "PT1H"
      range    = null
    }
  }
}

resource "azurerm_monitor_scheduled_query_rules_alert_v2" "this" {
  for_each                  = local.log_alerts
  name                      = each.key
  resource_group_name       = azurerm_resource_group.this.name
  location                  = azurerm_resource_group.this.location
  scopes                    = [each.value.scope]
  severity                  = 2
  evaluation_frequency      = "PT1H"
  window_duration           = each.value.window
  query_time_range_override = each.value.range
  skip_query_validation     = true # the tables do not exist before the first log line
  criteria {
    query                   = each.value.query
    metric_measure_column   = "n"
    time_aggregation_method = "Maximum"
    operator                = each.value.operator
    threshold               = each.value.limit
  }
  action { action_groups = [azurerm_monitor_action_group.mail.id] }
}
