import type { Metadata } from "next";
import { AiSettings } from "@/components/ai-settings";

export const metadata: Metadata = { title: "AI settings" };

export default function AiSettingsPage() {
  return <AiSettings />;
}
