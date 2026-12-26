import { Suspense } from "react";
import { SignIn } from "@/components/SignIn";

export const metadata = { title: "Sign in | Report designer" };

export default function SignInPage() {
  // The form reads the address it is shown at, which is only known when the page is asked for.
  return (
    <Suspense>
      <SignIn />
    </Suspense>
  );
}
