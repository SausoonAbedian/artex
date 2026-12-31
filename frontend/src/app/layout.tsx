import type { Metadata } from "next";
import { App } from "@/components/app";
import "./globals.css";

export const metadata: Metadata = { title: { default: "Artex", template: "%s · Artex" }, robots: { index: false, follow: false } };

export default function RootLayout({ children }: LayoutProps<"/">) {
  return (
    <html lang="en">
      <body>
        <App>{children}</App>
      </body>
    </html>
  );
}
