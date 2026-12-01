import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  // Static export (ADR-0006): Switchboard.Api serves the files in out/. The generated
  // cacheComponents and partialPrefetching are removed because they cannot be used
  // with output: 'export' (Simon's decision, 2026-12-01).
  output: 'export',
  turbopack: {
    rules: {
      "*.css": {
        loaders: ["@tailwindcss/turbopack"],
        as: "*.css",
      },
    },
  },
};

export default nextConfig;
