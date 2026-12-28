# Infrastructure

Terraform for the Ledger Sudoku backend in Azure, France Central. This repo is public: subscription, tenant and object IDs, e-mail addresses, `terraform.tfvars`, state and plan files never go into Git.

| Folder | Contents |
|---|---|
| `platform/` | What stays: network, SQL, storage, Service Bus, registry, Key Vault, identities, monitoring |
| `apps/` | What can be destroyed to save money: Container Apps, jobs, Functions. Reads the `platform` outputs |
| `sql/` | Image of the `sqladmin` job, which creates the database users |
| `create-state.ps1` | Creates the account for the Terraform state, once |

Only a person runs `terraform apply`. GitHub Actions can plan, push images and deploy code.

## First deploy

1. `az login`. Every provider must be `Registered`:

   ```powershell
   foreach ($p in 'App','ContainerRegistry','Insights','KeyVault','ManagedIdentity','Network','OperationalInsights','ServiceBus','Sql','Storage','Web') {
     "{0,-22} {1}" -f $p, (az provider show -n "Microsoft.$p" --query registrationState -o tsv)
   }
   ```

2. `./infra/create-state.ps1 -Suffix <5 lowercase letters or digits>`
3. In `platform`: copy `terraform.tfvars.example` to `terraform.tfvars`, fill it in, then:

   ```powershell
   terraform init -backend-config="storage_account_name=stledgertf<suffix>"
   terraform plan -out=tfplan
   terraform apply tfplan
   ```

4. In GitHub, set the environment `azure-deploy`, the secrets and the variables below. Set `IMAGES_READY` to `true`, then push a change to `.github/azure-run.txt`.
5. In `apps`: the same as step 3, with the three image digests from the workflow summary.
6. Set `API_URL`, `FUNCTION_APP_NAME` and `PLAN_READY=true`.
7. Start the jobs in this order, and wait for `Succeeded` each time: `caj-ledger-sqladmin`, `caj-ledger-migrate`, `caj-ledger-sqladmin`.
8. Set `APPS_READY=true` and push a change to `.github/azure-run.txt`.

The API starts with a placeholder audience, so nobody can sign in until `auth.audience` has the real client ID.

## GitHub settings

| Kind | Names |
|---|---|
| Repository variables | `PLAN_READY`, `IMAGES_READY`, `APPS_READY`, `ACR_NAME`, `STATE_ACCOUNT_NAME`, `API_URL`, `FUNCTION_APP_NAME` |
| Repository secrets | `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_PLAN_CLIENT_ID`, `AZURE_DEPLOY_CLIENT_ID`, `TFVARS_PLATFORM`, `TFVARS_APPS` |
| Environment `azure-deploy` | only branch `azure`, with a required reviewer |

`TFVARS_*` hold the text of each `terraform.tfvars`.

## Pause and destroy

- **Pause:** set `APPS_READY` and `PLAN_READY` to `false`, then `terraform destroy` in `apps`. Data, images and the key stay.
- **Resume:** put the current image digests in `terraform.tfvars` and apply. The API address changes, so update `API_URL` and `VITE_API_URL`.
- **Destroy everything:** `apps` first, then remove `prevent_destroy` from the database and destroy `platform`. This deletes all player data.
- Never use `-refresh=false`: it could put an old image back.
