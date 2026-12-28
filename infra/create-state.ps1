# Creates the storage account that holds the Terraform state. Run it once, by hand, before the first init.
# Nothing in Terraform manages this account. Needs "az login" and the right subscription.
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[a-z0-9]{5}$')]
    [string]$Suffix
)

$ErrorActionPreference = 'Stop'
$rg = 'rg-ledger-tfstate'
$account = "stledgertf$Suffix"
$location = 'francecentral'

# PowerShell does not stop when a program such as az fails, so check every call.
function Invoke-Az {
    $output = & az @args
    if ($LASTEXITCODE -ne 0) { throw "az $($args[0..2] -join ' ') failed with exit code $LASTEXITCODE." }
    $output
}

Invoke-Az group create -n $rg -l $location -o none
Invoke-Az storage account create -n $account -g $rg -l $location --sku Standard_LRS --kind StorageV2 `
    --min-tls-version TLS1_2 --allow-blob-public-access false --allow-shared-key-access false -o none
Invoke-Az storage account blob-service-properties update -n $account -g $rg `
    --enable-versioning true --enable-delete-retention true --delete-retention-days 14 -o none

# Being Owner does not give access to the data in the account.
$scope = Invoke-Az storage account show -n $account -g $rg --query id -o tsv
$me = Invoke-Az ad signed-in-user show --query id -o tsv
Invoke-Az role assignment create --assignee-object-id $me --assignee-principal-type User `
    --role 'Storage Blob Data Contributor' --scope $scope -o none

# The role needs a few minutes before it works.
for ($try = 1; ; $try++) {
    & az storage container create -n tfstate --account-name $account --auth-mode login -o none
    if ($LASTEXITCODE -eq 0) { break }
    if ($try -eq 20) { throw 'The container could not be created after 10 minutes.' }
    Write-Host "Waiting for the role assignment ($try of 20)..."
    Start-Sleep -Seconds 30
}

Invoke-Az lock create -n keep-state --lock-type CanNotDelete --resource-group $rg -o none

Write-Host "state_account_name = `"$account`""
Write-Host "state_container_id = `"$scope/blobServices/default/containers/tfstate`""
Write-Host 'Keep these values in terraform.tfvars only. The second one contains your subscription ID.'
