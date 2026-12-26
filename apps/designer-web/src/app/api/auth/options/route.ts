import { connection } from "next/server";
import { authConfig, configProblem } from "@/lib/auth/config";

/** Which ways to sign in this designer offers. Nothing secret: the sign-in page needs it to draw itself. */
export async function GET() {
  // Answered for each request, from the settings the server is running with, never from a copy made at build time.
  await connection();
  const config = authConfig();
  return Response.json({ enabled: config.enabled, oidc: config.oidc !== null, local: config.local !== null, problem: configProblem(config) }, { headers: { "cache-control": "no-store" } });
}
