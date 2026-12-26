"use client";

import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { useEffect, useState } from "react";
import styles from "./signin.module.css";

type Options = { enabled: boolean; oidc: boolean; local: boolean; problem: string | null };

const ERRORS: Record<string, string> = {
  wrong: "That name and password do not match. Check both and try again.",
  wait: "Too many attempts. Wait five minutes, then try again.",
  provider: "Your organisation's sign-in did not complete. Try again.",
  notallowed: "You are signed in with your organisation, but this designer is not open to your account. Ask its owner to add you.",
  unavailable: "Sign-in is not set up on this designer.",
};

/** The sign-in page: through the organisation's identity provider, or with the local account, whichever is set up. */
export function SignIn() {
  const params = useSearchParams();
  const next = params.get("next") ?? "";
  const error = params.get("error");
  const [options, setOptions] = useState<Options | null>(null);
  const [unreachable, setUnreachable] = useState(false);

  useEffect(() => {
    let cancelled = false;
    fetch("/api/auth/options", { cache: "no-store" })
      .then((response) => response.json())
      .then((value: Options) => !cancelled && setOptions(value))
      .catch(() => !cancelled && setUnreachable(true));
    return () => {
      cancelled = true;
    };
  }, []);

  return (
    <main className={styles.page}>
      <div className={styles.panel}>
        <h1 className={styles.heading}>Report designer</h1>
        <p className={styles.lede}>Sign in to design and publish report templates.</p>

        {error && ERRORS[error] && (
          <p className={styles.problem} role="alert">
            {ERRORS[error]}
          </p>
        )}

        {unreachable ? (
          <p className={styles.problem} role="alert">
            The designer could not be reached. Check your connection and reload the page.
          </p>
        ) : options === null ? (
          <p className={styles.muted}>Loading…</p>
        ) : !options.enabled ? (
          <p className={styles.muted}>
            Sign-in is switched off on this designer. <Link href="/">Open the designer</Link>
          </p>
        ) : options.problem ? (
          <p className={styles.problem} role="alert">
            Sign-in is not set up yet. {options.problem}
          </p>
        ) : (
          <>
            {options.oidc && (
              <a className={`btn btn-primary ${styles.wide}`} href={`/api/auth/oidc/start${next ? `?next=${encodeURIComponent(next)}` : ""}`}>
                Sign in with your organisation
              </a>
            )}
            {options.oidc && options.local && <p className={styles.or}>or with the local account</p>}
            {options.local && (
              <form className={styles.form} method="post" action="/api/auth/local">
                <input type="hidden" name="next" value={next} />
                <label>
                  <span className={styles.label}>Name</span>
                  <input className="input" name="user" autoComplete="username" required autoFocus={!options.oidc} />
                </label>
                <label>
                  <span className={styles.label}>Password</span>
                  <input className="input" name="password" type="password" autoComplete="current-password" required />
                </label>
                <button className={`btn ${options.oidc ? "" : "btn-primary"} ${styles.wide}`}>Sign in</button>
              </form>
            )}
          </>
        )}
      </div>
    </main>
  );
}
