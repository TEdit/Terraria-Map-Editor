// Workers reject static files over 25 MiB, so build-web.ps1 ships only the Brotli copy of such a file.
// Cloudflare serves every other file itself and calls this Worker only when no file matches the request.
export default {
  async fetch(request, env) {
    const { origin, pathname } = new URL(request.url);
    if (pathname.startsWith("/_framework/") && pathname.endsWith(".wasm")) {
      const file = await env.ASSETS.fetch(new Request(`${origin}${pathname}.br`));
      if (file.ok) {
        return new Response(request.method === "HEAD" ? null : file.body, {
          encodeBody: "manual", // The body is already compressed.
          headers: {
            "Content-Type": "application/wasm",
            "Content-Encoding": "br",
            // The name contains a content hash. no-transform keeps the stored compression.
            "Cache-Control": "public, max-age=31536000, immutable, no-transform",
          },
        });
      }
    }
    return new Response("Not found", { status: 404 });
  },
};
