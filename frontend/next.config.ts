import type { NextConfig } from "next";

// Everything comes from this site itself: no third-party scripts, fonts, images or connections.
// Next.js starts its pre-built pages with inline scripts, which is why those are allowed.
const contentSecurityPolicy = [
  "default-src 'self'",
  `script-src 'self' 'unsafe-inline'${process.env.NODE_ENV === "development" ? " 'unsafe-eval'" : ""}`,
  "style-src 'self' 'unsafe-inline'",
  "img-src 'self' data: blob:",
  "object-src 'none'",
  "base-uri 'self'",
  "form-action 'self'",
  "frame-ancestors 'none'",
].join("; ");

const securityHeaders = [
  { key: "X-Content-Type-Options", value: "nosniff" },
  { key: "X-Frame-Options", value: "DENY" },
  { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
  { key: "Permissions-Policy", value: "camera=(), microphone=(), geolocation=()" },
  { key: "Content-Security-Policy", value: contentSecurityPolicy },
];

const nextConfig: NextConfig = {
  poweredByHeader: false,
  turbopack: {
    rules: {
      "*.css": { loaders: ["@tailwindcss/turbopack"] },
    },
  },
  // Next.js cuts larger uploads off at 10 MB. The API takes files up to 50 MB, with a form around them.
  experimental: { proxyClientMaxBodySize: "51mb" },
  headers: async () => [{ source: "/:path*", headers: securityHeaders }],
  // Browsers only talk to this site, so the API needs no CORS.
  // shortcut: a build keeps the address it was built with; read it on each call (proxy.ts, as Arkos does) when one image must serve staging and live.
  rewrites: async () => [{ source: "/api/:path*", destination: `${process.env.BACKEND_URL ?? "http://localhost:5073"}/:path*` }],
};

export default nextConfig;
