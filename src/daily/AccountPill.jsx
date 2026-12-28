import React from "react";

// Signing in and out on the web. Shown on the menu only, because both leave the page.
export default function AccountPill({ T, fontScale = 1, provider, status, displayName, disabled, onSignIn, onSignOut }) {
  const fs = (px) => Math.round(px * fontScale);
  const buttonStyle = {
    background: "transparent",
    border: `1px solid ${T.border}`,
    borderRadius: 20,
    padding: "6px 14px",
    color: T.accent,
    fontSize: fs(13),
    fontWeight: 600,
  };

  if (status === "opening" || status === "finishing") {
    return (
      <span role="status" style={{ color: T.textMuted, fontSize: fs(13) }}>
        {status === "opening" ? "Opening the sign-in page…" : "Signing you in…"}
      </span>
    );
  }

  const signOutButton = (
    <button onClick={onSignOut} disabled={disabled} style={buttonStyle}>
      Sign out
    </button>
  );

  if (status === "signedIn") {
    return (
      <>
        <span
          title={displayName ?? undefined}
          style={{
            color: T.textMuted,
            fontSize: fs(13),
            maxWidth: 130,
            overflow: "hidden",
            textOverflow: "ellipsis",
            whiteSpace: "nowrap",
          }}
        >
          {displayName ?? "Signed in"}
        </span>
        {signOutButton}
      </>
    );
  }

  const label = provider === "microsoft" ? "Sign in with Microsoft" : "Sign in";
  return (
    <>
      <button onClick={onSignIn} disabled={disabled} style={buttonStyle}>
        {status === "expired" ? "Sign in again" : label}
      </button>
      {status === "expired" && signOutButton}
    </>
  );
}
