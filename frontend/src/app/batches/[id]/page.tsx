import type { Metadata } from "next";
import { BatchView } from "@/components/batch-view";

export const metadata: Metadata = { title: "Drafts" };

export default async function BatchPage({ params }: PageProps<"/batches/[id]">) {
  const { id } = await params;
  return <BatchView key={id} id={id} />;
}
