import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  // The badge sits on the data fields. Errors still show without it.
  devIndicators: false,
  cacheComponents: true,
  partialPrefetching: true,
};

export default nextConfig;
