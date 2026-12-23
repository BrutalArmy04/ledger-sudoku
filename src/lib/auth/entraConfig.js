// The build settings for signing in on the web. Two providers are supported:
//   "externalId": an Entra External ID tenant (<subdomain>.ciamlogin.com)
//   "microsoft":  personal Microsoft accounts (login.microsoftonline.com/consumers)

// Microsoft's fixed tenant for personal accounts. Their tokens never carry the app owner's tenant.
export const PERSONAL_ACCOUNTS_TENANT_ID = "9188040d-6c67-4c5b-b112-36a304b66dad";

const SETTINGS = Object.freeze([
  "VITE_ENTRA_AUTHORITY",
  "VITE_ENTRA_TENANT_ID",
  "VITE_ENTRA_CLIENT_ID",
  "VITE_ENTRA_API_SCOPE",
]);

const GUID = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";
const GUID_ONLY = new RegExp(`^${GUID}$`, "i");
const API_SCOPE = new RegExp(`^api://${GUID}/[^/\\s]+$`, "i");
const MICROSOFT_AUTHORITY = new RegExp(
  `^https://login\\.microsoftonline\\.com/(?:consumers|${PERSONAL_ACCOUNTS_TENANT_ID})/v2\\.0$`,
  "i"
);
const EXTERNAL_ID_AUTHORITY = new RegExp(`^https://([a-z0-9-]+\\.ciamlogin\\.com)/(${GUID})/v2\\.0$`, "i");

// The id in lower case, or null if it is not a usable GUID.
export function normalizeGuid(value) {
  if (typeof value !== "string" || !GUID_ONLY.test(value)) return null;
  return /^[0-]+$/.test(value) ? null : value.toLowerCase();
}

function readProvider(authority, tenantId) {
  if (MICROSOFT_AUTHORITY.test(authority)) {
    return tenantId === PERSONAL_ACCOUNTS_TENANT_ID ? { provider: "microsoft", knownAuthorities: [] } : null;
  }
  const [, host, authorityTenant] = EXTERNAL_ID_AUTHORITY.exec(authority) ?? [];
  if (!host || authorityTenant.toLowerCase() !== tenantId) return null;
  return {
    provider: "externalId",
    // The tenant may name itself by its id instead of its subdomain.
    knownAuthorities: [host.toLowerCase(), `${tenantId}.ciamlogin.com`],
  };
}

// Returns { config, problem }. Both are null when no setting is present. `problem` names the settings
// but never repeats their values.
export function readEntraConfig(env) {
  const read = (name) => (typeof env?.[name] === "string" ? env[name].trim() : "");
  const off = (problem) => ({ config: null, problem });

  if (SETTINGS.every((name) => !read(name))) return off(null);
  if (read("VITE_DEV_AUTH") === "true") {
    return off("VITE_DEV_AUTH and the VITE_ENTRA_* settings cannot be used together.");
  }

  const missing = [...SETTINGS, "VITE_API_URL"].filter((name) => !read(name));
  if (missing.length > 0) return off(`Missing: ${missing.join(", ")}.`);

  const authority = read("VITE_ENTRA_AUTHORITY");
  const tenantId = normalizeGuid(read("VITE_ENTRA_TENANT_ID"));
  const clientId = normalizeGuid(read("VITE_ENTRA_CLIENT_ID"));
  const apiScope = read("VITE_ENTRA_API_SCOPE");
  if (!tenantId) return off("VITE_ENTRA_TENANT_ID must be a GUID.");
  if (!clientId) return off("VITE_ENTRA_CLIENT_ID must be a GUID.");
  if (!API_SCOPE.test(apiScope)) {
    return off("VITE_ENTRA_API_SCOPE must look like api://<api client id>/<scope name>.");
  }
  const provider = readProvider(authority, tenantId);
  if (!provider) return off("VITE_ENTRA_AUTHORITY is not supported or does not match VITE_ENTRA_TENANT_ID.");

  return {
    problem: null,
    config: {
      ...provider,
      // MSAL reads the last part as the tenant, so the version must not be there.
      authority: authority.replace(/\/v2\.0$/i, ""),
      tenantId,
      clientId,
      apiScope,
    },
  };
}
