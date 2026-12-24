// Taskbeat — посредник для отзывов и баг-репортов.
// Принимает форму из приложения и пересылает её в Telegram-бота.
// Токен бота хранится только здесь, в секретах Cloudflare (BOT_TOKEN, CHAT_ID), — в приложении его нет.
//
// Запрос: POST /feedback, multipart/form-data
//   kind     — bug | idea | review
//   text     — текст (до 3500 символов)
//   contact  — как связаться (необязательно)
//   app      — версия и Windows (необязательно)
//   image    — скриншот PNG/JPEG (необязательно, до 8 МБ)

const MAX_TEXT = 3500;
const MAX_IMAGE = 8 * 1024 * 1024;
const PER_HOUR = 5; // отзывов в час с одного адреса

const hits = new Map(); // простой лимит в памяти воркера: ip -> [время...]

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (request.method === "POST" && url.pathname === "/lastfm") return lastfm(request, env);
    if (request.method !== "POST" || url.pathname !== "/feedback") return reply(404, "not found");
    if (!env.BOT_TOKEN || !env.CHAT_ID) return reply(500, "relay is not configured");
    if (request.headers.get("X-Taskbeat") !== "1") return reply(400, "bad client");

    const ip = request.headers.get("CF-Connecting-IP") || "?";
    if (limited(ip)) return reply(429, "too many requests");

    let form;
    try { form = await request.formData(); } catch { return reply(400, "bad form"); }

    const kind = { bug: "🐞 Баг", idea: "💡 Идея", review: "💬 Отзыв" }[form.get("kind")] || "💬 Отзыв";
    const text = clean(form.get("text"), MAX_TEXT);
    if (text.length < 3) return reply(400, "empty text");
    const contact = clean(form.get("contact"), 200);
    const app = clean(form.get("app"), 200);

    const message =
      `<b>${kind}</b>\n\n${esc(text)}` +
      (contact ? `\n\n<b>Контакт:</b> ${esc(contact)}` : "") +
      (app ? `\n<i>${esc(app)}</i>` : "");

    const image = form.get("image");
    const api = `https://api.telegram.org/bot${env.BOT_TOKEN}`;
    let res;
    if (image && typeof image !== "string" && image.size > 0) {
      if (image.size > MAX_IMAGE) return reply(413, "image too large");
      if (!/^image\/(png|jpeg)$/.test(image.type)) return reply(415, "image must be png or jpeg");
      // подпись к фото — до 1024 символов; длинный текст отправляем отдельным сообщением
      if (message.length > 1000) {
        res = await tg(`${api}/sendMessage`, json({ chat_id: env.CHAT_ID, text: message, parse_mode: "HTML" }));
        if (!res.ok) return reply(502, "telegram error");
      }
      const fd = new FormData();
      fd.append("chat_id", env.CHAT_ID);
      fd.append("photo", image, image.name || "screenshot.jpg");
      if (message.length <= 1000) { fd.append("caption", message); fd.append("parse_mode", "HTML"); }
      res = await tg(`${api}/sendPhoto`, { method: "POST", body: fd });
      // слишком большое для «фото» — отправляем файлом
      if (!res.ok) {
        const fd2 = new FormData();
        fd2.append("chat_id", env.CHAT_ID);
        fd2.append("document", image, image.name || "screenshot.png");
        if (message.length <= 1000) { fd2.append("caption", message); fd2.append("parse_mode", "HTML"); }
        res = await tg(`${api}/sendDocument`, { method: "POST", body: fd2 });
      }
    } else {
      res = await tg(`${api}/sendMessage`, json({ chat_id: env.CHAT_ID, text: message, parse_mode: "HTML" }));
    }
    return res.ok ? reply(200, "ok") : reply(502, "telegram error");
  },
};

function limited(ip) {
  const now = Date.now();
  const list = (hits.get(ip) || []).filter((t) => now - t < 3600_000);
  if (list.length >= PER_HOUR) { hits.set(ip, list); return true; }
  list.push(now);
  hits.set(ip, list);
  if (hits.size > 5000) hits.clear();
  return false;
}

const clean = (v, max) => (typeof v === "string" ? v.trim().slice(0, max) : "");
const esc = (s) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
const json = (o) => ({ method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify(o) });
const tg = (u, init) => fetch(u, init);
const reply = (status, text) => new Response(text, { status, headers: { "content-type": "text/plain; charset=utf-8" } });

const lfmHits = new Map();
const lfmReply = (data, status = 200) =>
  Response.json(data, { status, headers: { "cache-control": "no-store" } });

function validTrack(args, suffix, scrobble) {
  const has = key => Object.hasOwn(args, key + suffix);
  const get = key => args[key + suffix];
  return has("artist") && get("artist").trim() && has("track") && get("track").trim()
    && (!has("duration") || /^\d{1,8}$/.test(get("duration")))
    && (scrobble ? /^\d{10}$/.test(get("timestamp")) : !has("timestamp"));
}

function validArgs(a) {
  if (!a || typeof a !== "object" || Array.isArray(a)) return false;
  const keys = Object.keys(a);
  if (keys.some(k => typeof a[k] !== "string" || a[k].length > 2048)) return false;
  if (a.method === "auth.getToken") return keys.length === 1;
  if (a.method === "auth.getSession") return keys.length === 2 && /^[a-z0-9]{16,128}$/i.test(a.token || "");
  const scrobble = a.method === "track.scrobble";
  if ((!scrobble && a.method !== "track.updateNowPlaying") || !/^[a-z0-9_-]{16,128}$/i.test(a.sk || "")) return false;
  const batch = Object.hasOwn(a, "track[0]");
  if (batch && !scrobble) return false;
  let max = 0;
  for (const k of keys) {
    if (k === "method" || k === "sk") continue;
    const m = /^(artist|track|album|duration|timestamp)(?:\[(0|[1-9]|[1-4]\d)\])?$/.exec(k);
    if (!m || batch !== (m[2] !== undefined)) return false;
    max = Math.max(max, Number(m[2] || 0));
  }
  for (let i = 0; i <= max; i++)
    if (!validTrack(a, batch ? "[" + i + "]" : "", scrobble)) return false;
  return true;
}

async function lastfm(request, env) {
  if (!env.LASTFM_API_KEY || !env.LASTFM_SECRET) return lfmReply({}, 503);
  if (request.headers.get("content-type")?.split(";")[0] !== "application/json" || !request.body)
    return lfmReply({}, 415);
  const ip = request.headers.get("CF-Connecting-IP") || "?";
  const now = Date.now();
  let bucket = lfmHits.get(ip);
  if (!bucket || bucket.until <= now) {
    if (lfmHits.size >= 5000) {
      for (const [k,v] of lfmHits) if (v.until <= now) lfmHits.delete(k);
      if (lfmHits.size >= 5000) return lfmReply({}, 429);
    }
    bucket = { until: now + 60000, hits: 0 };
    lfmHits.set(ip, bucket);
  }
  if (++bucket.hits > 90) return lfmReply({}, 429);
  let args;
  try {
    let bytes = 0, text = "";
    const decoder = new TextDecoder("utf-8", { fatal: true });
    for await (const chunk of request.body) {
      bytes += chunk.byteLength;
      if (bytes > 262144) return lfmReply({}, 413);
      text += decoder.decode(chunk, { stream: true });
    }
    args = JSON.parse(text + decoder.decode());
  } catch { return lfmReply({}, 400); }
  if (!validArgs(args)) return lfmReply({}, 400);
  args.api_key = env.LASTFM_API_KEY;
  const input = Object.keys(args).sort().map(k => k + args[k]).join("") + env.LASTFM_SECRET;
  const digest = await crypto.subtle.digest("MD5", new TextEncoder().encode(input));
  args.api_sig = Array.from(new Uint8Array(digest), b => b.toString(16).padStart(2, "0")).join("");
  args.format = "json";
  const auth = args.method.startsWith("auth.");
  const params = new URLSearchParams(args);
  try {
    const response = await fetch("https://ws.audioscrobbler.com/2.0/" + (auth ? "?" + params : ""), {
      method: auth ? "GET" : "POST", redirect: "error", body: auth ? undefined : params,
      headers: { "user-agent": "Taskbeat/1.2.1 (github.com/danseraga-spec/taskbeat)" }
    });
    const data = await response.json();
    if (Number.isInteger(data.error)) return lfmReply({ error: data.error });
    if (!response.ok) return lfmReply({}, 502);
    if (args.method === "auth.getToken" && data.token)
      return lfmReply({ token: data.token, api_key: args.api_key });
    if (args.method === "auth.getSession" && data.session?.key && data.session.name)
      return lfmReply({ session: { key: data.session.key, name: data.session.name } });
    if (!auth && (args.method === "track.scrobble" ? data.scrobbles : data.nowplaying))
      return lfmReply({ ok: true });
  } catch {}
  return lfmReply({}, 502);
}
