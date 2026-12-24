import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import worker from "./worker.js";

// Node WebCrypto lacks the Worker's legacy MD5 digest.
Object.defineProperty(globalThis, "crypto", { value: { subtle: {
  digest: (alg, data) => createHash(alg).update(data).digest()
} } });
const env = { LASTFM_API_KEY: "test", LASTFM_SECRET: "dummy" };
const sk = "x".repeat(32);
const post = (body, config = env, path = "/lastfm") => worker.fetch(
  new Request("https://example.test" + path, { method: "POST",
    headers: { "content-type": "application/json" }, body: JSON.stringify(body) }), config);
let calls = 0;
globalThis.fetch = async (url, opts) => {
  calls++;
  const u = new URL(url);
  assert.equal(u.host, "ws.audioscrobbler.com");
  const p = opts.body || u.searchParams;
  assert.equal(p.get("api_key"), "test");
  const method = p.get("method");
  assert.equal(opts.method, method.startsWith("auth.") ? "GET" : "POST");
  const sig = p.get("api_sig");
  p.delete("api_sig"); p.delete("format"); p.sort();
  assert.equal(sig, createHash("md5").update([...p].flat().join("") + "dummy").digest("hex"));
  return Response.json({ token: sk, session: { name: "test", key: sk },
    nowplaying: {}, scrobbles: {}, extra: "private" });
};
const token = { method: "auth.getToken" };
const track = { method: "track.updateNowPlaying", artist: "тест", track: "a & b", sk };
const batch = { method: "track.scrobble", sk };
for (let i = 0; i < 50; i++) {
  for (const [k,v] of Object.entries({ artist: "a", track: "b", timestamp: "1770000000" }))
    batch[k + "[" + i + "]"] = v;
}
for (const args of [token, {method:"auth.getSession", token:sk}, track, batch,
  {...track, method:"track.scrobble", timestamp:"1770000000"}]) {
  const r = await post(args);
  assert.equal(r.status, 200);
  assert.doesNotMatch(await r.text(), /private|dummy|api_sig/);
}
for (const arg of [{...token, api_key:"other"}, {...track,method:"track.love"},
  {...track, api_sig:"x"}, {...batch,"track[50]":"a"}, {...track,sk:""}])
  assert.equal((await post(arg)).status,400);
assert.equal((await post(token, {})).status,503);
assert.equal((await post(token, {}, "/feedback")).status,500);
assert.equal(calls,5);
console.log("Worker tests passed");
