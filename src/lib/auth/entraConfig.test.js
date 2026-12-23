import { describe, expect, it } from "vitest";
import { PERSONAL_ACCOUNTS_TENANT_ID, normalizeGuid, readEntraConfig } from "./entraConfig.js";

const TENANT = "11111111-1111-4111-8111-111111111111";
const CLIENT = "22222222-2222-4222-8222-222222222222";
const API = "33333333-3333-4333-8333-333333333333";

const personal = {
  VITE_API_URL: "https://api.example.test",
  VITE_ENTRA_AUTHORITY: "https://login.microsoftonline.com/consumers/v2.0",
  VITE_ENTRA_TENANT_ID: PERSONAL_ACCOUNTS_TENANT_ID,
  VITE_ENTRA_CLIENT_ID: CLIENT,
  VITE_ENTRA_API_SCOPE: `api://${CLIENT}/games.access`,
};
const external = {
  ...personal,
  VITE_ENTRA_AUTHORITY: `https://contoso.ciamlogin.com/${TENANT}/v2.0`,
  VITE_ENTRA_TENANT_ID: TENANT,
  VITE_ENTRA_API_SCOPE: `api://${API}/games.access`,
};

describe("readEntraConfig", () => {
  it("accepts personal Microsoft accounts", () => {
    expect(readEntraConfig(personal)).toEqual({
      problem: null,
      config: {
        provider: "microsoft",
        knownAuthorities: [],
        authority: "https://login.microsoftonline.com/consumers",
        tenantId: PERSONAL_ACCOUNTS_TENANT_ID,
        clientId: CLIENT,
        apiScope: `api://${CLIENT}/games.access`,
      },
    });
  });

  it("accepts an External ID tenant and trusts both of its addresses", () => {
    expect(readEntraConfig(external)).toEqual({
      problem: null,
      config: {
        provider: "externalId",
        knownAuthorities: ["contoso.ciamlogin.com", `${TENANT}.ciamlogin.com`],
        authority: `https://contoso.ciamlogin.com/${TENANT}`,
        tenantId: TENANT,
        clientId: CLIENT,
        apiScope: `api://${API}/games.access`,
      },
    });
  });

  it("is quietly off without any setting", () => {
    for (const env of [undefined, {}, { VITE_API_URL: "https://api.example.test", VITE_DEV_AUTH: "true" }]) {
      expect(readEntraConfig(env)).toEqual({ config: null, problem: null });
    }
    expect(readEntraConfig({ VITE_ENTRA_CLIENT_ID: "  " })).toEqual({ config: null, problem: null });
  });

  it.each(Object.keys(personal))("is off and names %s when it is missing", (name) => {
    const { config, problem } = readEntraConfig({ ...personal, [name]: " " });
    expect(config).toBeNull();
    expect(problem).toBe(`Missing: ${name}.`);
  });

  it("refuses to run together with the dev personas", () => {
    const { config, problem } = readEntraConfig({ ...personal, VITE_DEV_AUTH: "true" });
    expect(config).toBeNull();
    expect(problem).toContain("VITE_DEV_AUTH");
  });

  it.each([
    ["the app owner's tenant with personal accounts", { ...personal, VITE_ENTRA_TENANT_ID: TENANT }],
    ["the personal tenant with External ID", { ...external, VITE_ENTRA_TENANT_ID: PERSONAL_ACCOUNTS_TENANT_ID }],
    ["any Microsoft account", { ...personal, VITE_ENTRA_AUTHORITY: "https://login.microsoftonline.com/common/v2.0" }],
    ["a work tenant", { ...personal, VITE_ENTRA_AUTHORITY: `https://login.microsoftonline.com/${TENANT}/v2.0` }],
    ["another host", { ...personal, VITE_ENTRA_AUTHORITY: "https://login.example.test/consumers/v2.0" }],
    ["a look-alike host", { ...external, VITE_ENTRA_AUTHORITY: `https://contoso.ciamlogin.com.example.test/${TENANT}/v2.0` }],
    ["http", { ...external, VITE_ENTRA_AUTHORITY: `http://contoso.ciamlogin.com/${TENANT}/v2.0` }],
    ["no version", { ...personal, VITE_ENTRA_AUTHORITY: "https://login.microsoftonline.com/consumers" }],
    ["a tenant name", { ...external, VITE_ENTRA_TENANT_ID: "contoso.onmicrosoft.com" }],
    ["an empty client id", { ...personal, VITE_ENTRA_CLIENT_ID: "00000000-0000-0000-0000-000000000000" }],
    ["a short scope", { ...personal, VITE_ENTRA_API_SCOPE: "games.access" }],
    ["two scopes", { ...personal, VITE_ENTRA_API_SCOPE: `api://${CLIENT}/games.access openid` }],
  ])("refuses %s without repeating the values", (_, env) => {
    const { config, problem } = readEntraConfig(env);
    expect(config).toBeNull();
    expect(problem).toMatch(/VITE_ENTRA_/);
    for (const [name, value] of Object.entries(env)) {
      if (name.startsWith("VITE_ENTRA_")) expect(problem).not.toContain(value);
    }
  });
});

describe("normalizeGuid", () => {
  it("returns one spelling and refuses everything else", () => {
    expect(normalizeGuid("3F2504E0-4F89-41D3-9A0C-0305E82C3301")).toBe("3f2504e0-4f89-41d3-9a0c-0305e82c3301");
    expect(normalizeGuid("00000000-0000-0000-4a1b-2c3d4e5f6071")).toBe("00000000-0000-0000-4a1b-2c3d4e5f6071");
    for (const value of [null, undefined, 5, "", "alice", "00000000-0000-0000-0000-000000000000", " 3f2504e0-4f89-41d3-9a0c-0305e82c3301"]) {
      expect(normalizeGuid(value)).toBeNull();
    }
  });
});
