import { Suspense } from "react";
import { Designer } from "@/components/designer/Designer";

// The key is only known at request time, so it is read inside a Suspense boundary.
export default function TemplatePage({ params }: PageProps<"/templates/[key]">) {
  return <Suspense fallback={null}>{params.then(({ key }) => <Designer templateKey={key} />)}</Suspense>;
}
