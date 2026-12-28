variable "subscription_id" {
  type = string
}

variable "tenant_id" {
  type = string
}

variable "suffix" {
  type        = string
  description = "Makes global names unique: 5 lowercase letters or digits."
  validation {
    condition     = can(regex("^[a-z0-9]{5}$", var.suffix))
    error_message = "Use exactly 5 lowercase letters or digits."
  }
}

variable "alert_email" {
  type      = string
  sensitive = true
}

variable "state_container_id" {
  type        = string
  description = "Resource ID of the tfstate container. create-state.ps1 prints it."
}
