locals {
  # The same condition for every query about scores and refills.
  kql_results = "traces | where message startswith 'Processed game result message' | extend Outcome = tostring(customDimensions.Outcome), Reason = tostring(customDimensions.Reason), MessageId = tostring(customDimensions.MessageId), Delivery = toint(customDimensions.DeliveryCount)"
  kql_refills = "traces | where message startswith 'Puzzle bank refill finished'"

  workbook_panels = [
    {
      title  = "Daily submissions, by API answer"
      visual = "barchart"
      query  = <<-KQL
        requests
        | where name == 'POST /api/daily/submit'
        | extend Answer = case(resultCode == '202', '202 queued', resultCode == '409', '409 already scored', resultCode == '400', '400 invalid', resultCode)
        | summarize Submissions = sum(itemCount) by bin(timestamp, 1d), Answer
      KQL
    },
    {
      title  = "Outcomes and reject reasons"
      visual = "table"
      query  = <<-KQL
        ${local.kql_results}
        | extend Reason = iff(Outcome == 'DeadLetter', Reason, '')
        | distinct MessageId, Outcome, Reason
        | summarize Results = count() by Outcome, Reason
        | order by Results desc
      KQL
    },
    {
      title  = "Seconds from submit to verified score"
      visual = "table"
      query  = <<-KQL
        ${local.kql_results}
        | where Outcome == 'Accepted'
        | summarize Verified = min(timestamp) by operation_Id
        | join kind=inner (requests | where name == 'POST /api/daily/submit' and resultCode == '202' | summarize Submitted = min(timestamp) by operation_Id) on operation_Id
        | extend Seconds = (Verified - Submitted) / 1s
        | summarize Results = count(), p50 = round(percentile(Seconds, 50), 1), p95 = round(percentile(Seconds, 95), 1), Slowest = round(max(Seconds), 1) by Day = bin(Submitted, 1d)
        | order by Day desc
      KQL
    },
    {
      title  = "API response time (ms)"
      visual = "timechart"
      query  = <<-KQL
        requests
        | where name contains ' /api/'
        | summarize p50 = percentilew(duration, itemCount, 50), p95 = percentilew(duration, itemCount, 95) by bin(timestamp, 1h)
      KQL
    },
    {
      title  = "API requests and 5xx, by address"
      visual = "table"
      query  = <<-KQL
        requests
        | where name contains ' /api/'
        | summarize Requests = sum(itemCount), Errors5xx = sumif(itemCount, resultCode startswith '5'), p50 = round(percentilew(duration, itemCount, 50)), p95 = round(percentilew(duration, itemCount, 95)) by name
        | order by Errors5xx desc, Requests desc
      KQL
    },
    {
      title  = "Bank shortage per difficulty (0 = full; 6 or more = alert)"
      visual = "timechart"
      query  = <<-KQL
        ${local.kql_refills}
        | summarize Easy = max(toint(customDimensions.DeficitEasy)), Medium = max(toint(customDimensions.DeficitMedium)), Hard = max(toint(customDimensions.DeficitHard)), Expert = max(toint(customDimensions.DeficitExpert)), Master = max(toint(customDimensions.DeficitMaster)) by bin(timestamp, 1h)
      KQL
    },
    {
      title  = "Refill duration (seconds)"
      visual = "timechart"
      query  = <<-KQL
        ${local.kql_refills}
        | summarize Seconds = max(todouble(customDimensions.ElapsedMs)) / 1000 by bin(timestamp, 1h)
      KQL
    },
    {
      title  = "Dead letters"
      visual = "table"
      query  = <<-KQL
        ${local.kql_results}
        | where Outcome == 'DeadLetter'
        | summarize Time = min(timestamp), Delivery = max(Delivery) by MessageId, Reason
        | project Time, Reason, Delivery, MessageId
        | order by Time desc
      KQL
    },
  ]
}

resource "azurerm_application_insights_workbook" "overview" {
  name                = uuidv5("dns", "overview.ledger-sudoku") # must be a GUID; this one never changes
  resource_group_name = azurerm_resource_group.this.name
  location            = azurerm_resource_group.this.location
  display_name        = "Ledger Sudoku overview"
  source_id           = lower(azurerm_application_insights.this.id)
  data_json = jsonencode({
    version             = "Notebook/1.0"
    fallbackResourceIds = [azurerm_application_insights.this.id]
    items = concat(
      [{
        type = 9
        name = "time"
        content = {
          version = "KqlParameterItem/1.0"
          style   = "pills"
          parameters = [{
            id           = uuidv5("dns", "time.overview.ledger-sudoku")
            version      = "KqlParameterItem/1.0"
            name         = "TimeRange"
            label        = "Time range"
            type         = 4
            isRequired   = true
            value        = { durationMs = 604800000 } # 7 days
            typeSettings = { selectableValues = [for d in [1, 7, 14, 30] : { durationMs = d * 86400000 }] }
          }]
        }
      }],
      [for i, p in local.workbook_panels : {
        type        = 3
        name        = "panel-${i}"
        customWidth = "50"
        content = {
          version                  = "KqlItem/1.0"
          title                    = p.title
          query                    = trimspace(p.query)
          size                     = 0
          timeContextFromParameter = "TimeRange"
          queryType                = 0
          resourceType             = "microsoft.insights/components"
          visualization            = p.visual
          noDataMessage            = "No data in this period."
        }
      }],
    )
  })
}
