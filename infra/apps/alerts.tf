resource "azurerm_monitor_metric_alert" "api_5xx" {
  name                = "api-5xx"
  resource_group_name = local.platform.resource_group_name
  scopes              = [azurerm_container_app.api.id]
  frequency           = "PT5M"
  window_size         = "PT15M"
  severity            = 2
  criteria {
    metric_namespace = "Microsoft.App/containerapps"
    metric_name      = "Requests"
    aggregation      = "Total"
    operator         = "GreaterThan"
    threshold        = 4
    dimension {
      name     = "statusCodeCategory" # not verified against Azure yet
      operator = "Include"
      values   = ["5xx"]
    }
  }
  action { action_group_id = local.platform.action_group_id }
}

locals {
  log_alerts = {
    daily-missing = {
      scope    = local.platform.app_insights_id
      operator = "LessThan"
      limit    = 1
      query    = "traces | where timestamp > ago(25h) | where message startswith 'Daily puzzle ensured' | summarize n = count()"
      window   = "P1D"
      range    = "P2D" # the query may read 48 hours; ago(25h) sets the real limit
    }
    bank-low = {
      scope    = local.platform.app_insights_id
      operator = "GreaterThanOrEqual"
      limit    = 6 # one more than PuzzleBank:RotatePerRun
      query    = "traces | where message startswith 'Puzzle bank refill finished' | extend d = customDimensions | extend worst = max_of(toint(d.DeficitEasy), toint(d.DeficitMedium), toint(d.DeficitHard), toint(d.DeficitExpert), toint(d.DeficitMaster)) | summarize n = max(worst)"
      window   = "PT2H"
      range    = null
    }
  }
}

resource "azurerm_monitor_scheduled_query_rules_alert_v2" "this" {
  for_each                  = local.log_alerts
  name                      = each.key
  resource_group_name       = local.platform.resource_group_name
  location                  = local.platform.location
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
  action { action_groups = [local.platform.action_group_id] }
}
