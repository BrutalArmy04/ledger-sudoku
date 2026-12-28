variable "subscription_id" {
  type = string
}

variable "state_account_name" {
  type        = string
  description = "Storage account that holds the state of both stacks."
}

variable "api_image" {
  type        = string
  description = "First deploy only, as registry/api@sha256:... The pipeline changes it later."
}

variable "migrations_image" {
  type        = string
  description = "First deploy only. The pipeline changes it later."
}

variable "sqladmin_image" {
  type = string
}

variable "auth" {
  type = object({ authority = string, tenant_id = string, audience = string, scope = string })
}

variable "first_daily_date" {
  type        = string
  default     = null
  nullable    = true
  description = "UTC date of the first Daily, as yyyy-MM-dd."
}
