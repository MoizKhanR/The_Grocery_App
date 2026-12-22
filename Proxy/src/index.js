// Mama's Grocery proxy (Cloudflare Worker)
//
// The app sends:   POST /recipe   { recipe, catalog, device, steps?, free?, day? }   + header X-App-Token
// We answer with:  { items: [ { name, category } ] }                       (1.0.5 and older)
//            or:   { items: [...], recipe: { title, servings, time, ingredients[], steps[], tip } }   (when steps = true)
//
// Why this exists:
//  1) The Gemini key lives HERE (as a Cloudflare secret) - never inside the app, so nobody can steal it again.
//  2) The prompt lives HERE too - the key can only ever be used to build grocery lists, nothing else.
//  3) Daily limits per phone + for the whole app, so a script or a bug can never run up a bill.
//
// Cost savers (1.0.6) - none of them change what the user gets:
//  a) The big catalog goes FIRST in the prompt and the dish LAST. Gemini caches a repeated prompt start
//     automatically, and cached tokens cost about 10x less. (Before, the dish came first, so nothing was ever cached.)
//  b) Same dish again (by anyone) = answered from our own recipe cache. No Gemini call at all, and it's instant.
//  c) Every item Gemini returns is checked against the real catalog, so made-up items never reach the app.

const CACHE_DAYS = 30;

export default {
    async fetch(request, env) {
        const url = new URL(request.url);

        if (request.method !== "POST" || url.pathname !== "/recipe") {
            return Json({ error: "not_found" }, 404);
        }

        //Only our app knows this token (it's a speed bump, the daily limits are the real protection)
        if (request.headers.get("X-App-Token") !== env.APP_TOKEN) {
            return Json({ error: "unauthorized" }, 401);
        }

        //Read + clean what the app sent
        let body;
        try {
            body = await request.json();
        } catch {
            return Json({ error: "bad_request" }, 400);
        }

        const recipe = String(body.recipe ?? "").trim().slice(0, 300);
        const catalog = String(body.catalog ?? "").trim().slice(0, 60000);   //The whole catalog is ~35k characters
        const device = String(body.device ?? "").slice(0, 64) || request.headers.get("CF-Connecting-IP") || "unknown";
        const with_steps = body.steps === true;

        if (recipe === "" || catalog === "") {
            return Json({ error: "bad_request" }, 400);
        }

        //Free users: 3 a day, counted HERE, so reinstalling the app or changing the phone's date doesn't reset it.
        //(PRO users and 1.0.5 phones don't send "free", so nothing changes for them.)
        const counter = env.COUNTER.get(env.COUNTER.idFromName("usage"));
        const free_day = body.free === true ? Free_Day(body.day) : null;
        const count = async (action) => (await counter.fetch("https://counter/", {
            method: "POST",
            body: JSON.stringify({ device, action, free_day })
        })).json();

        if (free_day && !(await count("check_free")).ok) {
            return Json({ error: "free_limit" }, 402);
        }

        //Asked before (by anyone)? Free + instant
        const cache = env.RECIPES ? env.RECIPES.get(env.RECIPES.idFromName("recipes")) : null;
        const cache_key = await Cache_Key(recipe, catalog, with_steps);

        if (cache) {
            try {
                const hit = await (await cache.fetch("https://cache/get", {
                    method: "POST",
                    body: JSON.stringify({ key: cache_key })
                })).json();

                if (hit?.data) {
                    if (free_day) await count("add_free");   //No cost to us, but it's still one of their 3
                    return Json(hit.data, 200);
                }
            } catch (error) {
                console.log(`cache get failed: ${error}`);   //Never let the cache break a request
            }
        }

        //Daily limits (one counter for the whole app)
        const check = await count("check");

        if (!check.ok) {
            return Json({ error: "busy" }, 429);
        }

        //Ask Gemini (main model, main again after a short pause, then the fallback)
        const prompt = Build_Prompt(recipe, catalog, with_steps);
        const lookup = Catalog_Lookup(catalog);
        const attempts = [env.GEMINI_MODEL, env.GEMINI_MODEL, env.GEMINI_FALLBACK_MODEL];
        let was_busy = false;

        for (let i = 0; i < attempts.length; i++) {
            const model = attempts[i];
            if (i === 1) await new Promise(resolve => setTimeout(resolve, 1200));

            const result = await Ask_Gemini(model, prompt, env.GEMINI_KEY, lookup, with_steps);

            if (result.ok) {
                //Only answers count towards the limits
                await count("add");
                if (free_day && result.data.items.length > 0) await count("add_free");   //"No ingredients found" doesn't use one up

                //Remember good answers for next time
                if (cache && result.data.items.length > 0) {
                    try {
                        await cache.fetch("https://cache/put", {
                            method: "POST",
                            body: JSON.stringify({ key: cache_key, data: result.data })
                        });
                    } catch (error) {
                        console.log(`cache put failed: ${error}`);
                    }
                }

                if (result.usage) console.log(`${model} tokens: ${JSON.stringify(result.usage)}`);
                return Json(result.data, 200);
            }

            if (result.busy) was_busy = true;
            console.log(`${model} failed: ${result.error}`);
        }

        return was_busy ? Json({ error: "busy" }, 503) : Json({ error: "ai_failed" }, 502);
    }
};

//The phone's own date (so the 3 reset at the user's midnight, not UTC's). A date that can't be real falls back to ours.
//Moving the clock only borrows from tomorrow: every date can be used once, so nobody gains anything.
function Free_Day(day) {
    const today = Date.parse(new Date().toISOString().slice(0, 10));
    const theirs = /^\d{4}-\d{2}-\d{2}$/.test(String(day)) ? Date.parse(day) : NaN;
    const ok = Math.abs(theirs - today) <= 24 * 60 * 60 * 1000;
    return new Date(ok ? theirs : today).toISOString().slice(0, 10);
}

//The catalog comes FIRST and never changes between requests, so Gemini can cache it (cheaper).
//Everything that changes (the mode and the dish) comes after it.
function Build_Prompt(recipe, catalog, with_steps) {
    const head = `You are the AI chef inside Mama's Grocery, a grocery shopping app.

Here is the store's grocery catalog grouped by category (Category: item, item, ...):
${catalog}

Rules for "items" (the shopping list):
- Work out the ingredients needed for the dish, as accurately as possible.
- Every item MUST use a "name" and "category" copied EXACTLY from the catalog above.
- Search the catalog thoroughly. If the user says "chicken breast" and the catalog has "Chicken Breasts", use "Chicken Breasts".
- Some names appear in two categories (for example fresh "Basil" in Produce and dried "Basil" in Spices). Pick the one the dish really uses.
- If an ingredient isn't in the catalog, use the closest real match - or skip it. Never invent items that aren't in the catalog.
  Example: if the catalog has "Milk" but no "Yogurt", skip yogurt. If the user wants a burger with shaami kabab and the catalog has "Shaami Kabab", include it.
- The user may write in any language or mix languages (Roman Urdu, Spanish, Arabic...). Understand it, but always return catalog names.
- Only answer cooking / food requests. If the request isn't about cooking or groceries, return an empty list.
- No duplicates.
`;

    const list_only = `
Return ONLY valid JSON, no markdown, no explanation, in this shape:
{"items":[{"name":"Chicken Breasts","category":"Meat And Seafood"},{"name":"Yogurt","category":"Dairy And Eggs"}]}
`;

    const with_recipe = `
Also write the recipe itself, so the user can cook it:
- "title": the dish's proper name, short (e.g. "Chicken Biryani").
- "servings": how many people it serves, as text (e.g. "4").
- "time": total time, short (e.g. "45 min" or "1 hr 15 min").
- "ingredients": every ingredient with its amount, one per line, in common home measures (e.g. "500 g chicken, bone-in", "2 tbsp ginger garlic paste"). Include water, salt and other basics here even if they aren't in the catalog.
- "steps": clear numbered-style cooking steps, in order, 4 to 10 steps, one or two short sentences each. No step numbers inside the text.
- "tip": one short, genuinely useful chef's tip.
- Write the recipe in English, warm and simple, like a home cook explaining it.
- If the request isn't about cooking, return {"items":[],"recipe":null}.

Return ONLY valid JSON, no markdown, no explanation, in this shape:
{"items":[{"name":"Chicken Breasts","category":"Meat And Seafood"}],"recipe":{"title":"...","servings":"4","time":"45 min","ingredients":["..."],"steps":["..."],"tip":"..."}}
`;

    return `${head}${with_steps ? with_recipe : list_only}
The user wants to cook: "${recipe}"`;
}

//"Category: a, b, c" lines -> fast lookups to check Gemini's answer against the real catalog
function Catalog_Lookup(catalog) {
    const exact = new Map();      //"category|name" (lowercase) -> { name, category } spelled like the catalog
    const by_name = new Map();    //"name" (lowercase) -> first { name, category } with that name

    for (const line of catalog.split("\n")) {
        const colon = line.indexOf(":");
        if (colon <= 0) continue;

        const category = line.slice(0, colon).trim();
        for (const raw of line.slice(colon + 1).split(",")) {
            const name = raw.trim();
            if (name === "") continue;

            const row = { name, category };
            exact.set(`${category.toLowerCase()}|${name.toLowerCase()}`, row);
            if (!by_name.has(name.toLowerCase())) by_name.set(name.toLowerCase(), row);
        }
    }

    return { exact, by_name };
}

//Gemini's item -> the catalog's exact item, or null if it isn't in the catalog
function Match_Item(item, lookup) {
    const name = String(item?.name ?? "").trim().toLowerCase();
    const category = String(item?.category ?? "").trim().toLowerCase();
    if (name === "") return null;

    const tries = [name, name.endsWith("s") ? name.slice(0, -1) : `${name}s`, name.endsWith("es") ? name.slice(0, -2) : `${name}es`];

    for (const n of tries) {
        const hit = lookup.exact.get(`${category}|${n}`);
        if (hit) return hit;
    }
    for (const n of tries) {
        const hit = lookup.by_name.get(n);
        if (hit) return hit;
    }
    return null;
}

async function Ask_Gemini(model, prompt, key, lookup, with_steps) {
    try {
        //Pasted keys sometimes carry a stray space or line break - clean it
        const clean_key = String(key ?? "").trim();

        const request_body = JSON.stringify({
            contents: [{ role: "user", parts: [{ text: prompt }] }],
            generationConfig: {
                temperature: 0.2,
                responseMimeType: "application/json",
                maxOutputTokens: with_steps ? 6144 : 4096
            }
        });

        //Key in the header first (Google's recommended way)...
        let response = await fetch(`https://generativelanguage.googleapis.com/v1beta/models/${model}:generateContent`, {
            method: "POST",
            headers: { "Content-Type": "application/json", "x-goog-api-key": clean_key },
            body: request_body
        });

        //...and if Google says "invalid key", try the ?key= style (some key types only work that way)
        if (response.status === 400) {
            response = await fetch(`https://generativelanguage.googleapis.com/v1beta/models/${model}:generateContent?key=${encodeURIComponent(clean_key)}`, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: request_body
            });
        }

        if (!response.ok) {
            //Keep Google's own message - it says exactly what's wrong (bad key, bad model name...)
            const details = (await response.text()).replace(/\s+/g, " ").slice(0, 300);
            return { ok: false, busy: response.status === 429 || response.status === 503, error: `HTTP ${response.status} ${details}` };
        }

        const data = await response.json();
        const reply = (data?.candidates?.[0]?.content?.parts ?? []).map(part => part.text ?? "").join("");
        const parsed = Parse_Reply(reply);
        if (parsed === null) return { ok: false, error: "reply wasn't JSON" };

        //Only pass back real catalog items, spelled like the catalog, no duplicates
        const seen = new Set();
        const items = [];
        for (const raw of parsed.items) {
            const hit = Match_Item(raw, lookup);
            if (!hit) continue;

            const key = `${hit.category}|${hit.name}`.toLowerCase();
            if (seen.has(key)) continue;
            seen.add(key);
            items.push({ name: hit.name, category: hit.category });
            if (items.length >= 60) break;
        }

        const result = { items };
        if (with_steps) result.recipe = items.length > 0 ? Clean_Recipe(parsed.recipe) : null;

        return { ok: true, data: result, usage: data?.usageMetadata };
    } catch (error) {
        return { ok: false, error: String(error) };
    }
}

//Accepts {"items":[...], "recipe":{...}} or a bare [...] (older prompt style), returns { items, recipe } or null
function Parse_Reply(reply) {
    const text = String(reply ?? "").trim();

    const try_parse = (s) => { try { return JSON.parse(s); } catch { return undefined; } };

    let value = try_parse(text);

    if (value === undefined) {
        //Cut out anything before the first { or [ and after the last } or ] (just in case)
        const first = text.search(/[\[{]/);
        const last = Math.max(text.lastIndexOf("}"), text.lastIndexOf("]"));
        if (first < 0 || last <= first) return null;
        value = try_parse(text.slice(first, last + 1));
        if (value === undefined) return null;
    }

    if (Array.isArray(value)) return { items: value, recipe: null };
    if (value && typeof value === "object") {
        return { items: Array.isArray(value.items) ? value.items : [], recipe: value.recipe ?? null };
    }
    return null;
}

//Keep the recipe tidy and bounded, whatever Gemini sends
function Clean_Recipe(recipe) {
    if (!recipe || typeof recipe !== "object") return null;

    const text = (v, max) => String(v ?? "").replace(/\s+/g, " ").trim().slice(0, max);
    const lines = (v, max_lines, max_len) => (Array.isArray(v) ? v : [])
        .map(line => text(line, max_len).replace(/^(step\s*)?\d+[.):-]\s*/i, ""))   //Drop "1." / "Step 2:" the model sometimes adds
        .filter(line => line !== "")
        .slice(0, max_lines);

    const steps = lines(recipe.steps, 14, 400);
    if (steps.length === 0) return null;

    return {
        title: text(recipe.title, 80),
        servings: text(recipe.servings, 20),
        time: text(recipe.time, 30),
        ingredients: lines(recipe.ingredients, 30, 120),
        steps,
        tip: text(recipe.tip, 300)
    };
}

//Same dish (ignoring case, spaces and punctuation) + same catalog + same mode = same key
async function Cache_Key(recipe, catalog, with_steps) {
    const dish = recipe.toLowerCase().normalize("NFKC").replace(/[^\p{L}\p{N}]+/gu, " ").trim();
    const bytes = new TextEncoder().encode(`v1|${with_steps ? "steps" : "list"}|${dish}|${catalog}`);
    const hash = await crypto.subtle.digest("SHA-256", bytes);
    return [...new Uint8Array(hash)].map(b => b.toString(16).padStart(2, "0")).join("");
}

function Json(data, status) {
    return new Response(JSON.stringify(data), { status, headers: { "Content-Type": "application/json" } });
}

//Usage counter: today's count for the whole app + for each phone
//Lives in one Durable Object so every request sees the same numbers. Wipes itself every new day (UTC).
export class Usage_Counter {
    constructor(state, env) {
        this.state = state;
        this.env = env;
    }

    async fetch(request) {
        const { device, action, free_day } = await request.json();
        const storage = this.state.storage;
        const today = new Date().toISOString().slice(0, 10);

        //New day? Start fresh
        if ((await storage.get("day")) !== today) {
            //Keep the free counts of the last few days (time zones), drop everything else
            const keep_from = `free:${new Date(Date.now() - 3 * 24 * 60 * 60 * 1000).toISOString().slice(0, 10)}`;
            const old = [...(await storage.list()).keys()].filter(k => !(k.startsWith("free:") && k >= keep_from));
            for (let i = 0; i < old.length; i += 128) await storage.delete(old.slice(i, i + 128));
            await storage.put("day", today);
        }

        //Free recipes used by this phone on its own date
        if (action === "check_free" || action === "add_free") {
            const free_key = `free:${free_day}:${device}`;
            const used = (await storage.get(free_key)) ?? 0;
            if (action === "add_free") await storage.put(free_key, used + 1);
            return Response.json({ ok: used < Number(this.env.FREE_DAILY_LIMIT ?? 3) });
        }

        const app_total = (await storage.get("app")) ?? 0;
        const device_key = `device:${device}`;
        const device_total = (await storage.get(device_key)) ?? 0;

        if (app_total >= Number(this.env.GLOBAL_DAILY_LIMIT)) return Response.json({ ok: false, reason: "app" });
        if (device_total >= Number(this.env.DEVICE_DAILY_LIMIT)) return Response.json({ ok: false, reason: "device" });

        //"check" = just look, "add" = an answer was delivered, count it
        if (action === "add") {
            await storage.put({ app: app_total + 1, [device_key]: device_total + 1 });
        }

        return Response.json({ ok: true });
    }
}

//Recipe cache: answers we already paid for, kept for 30 days. Separate from the counter (which wipes daily).
export class Recipe_Cache {
    constructor(state, env) {
        this.state = state;
        this.env = env;
    }

    async fetch(request) {
        const url = new URL(request.url);
        const { key, data } = await request.json();
        const storage = this.state.storage;
        const now = Date.now();
        const max_age = CACHE_DAYS * 24 * 60 * 60 * 1000;

        if (url.pathname === "/get") {
            const entry = await storage.get(`r:${key}`);
            if (!entry || now - entry.at > max_age) return Response.json({ data: null });
            return Response.json({ data: entry.data });
        }

        if (url.pathname === "/put") {
            await storage.put(`r:${key}`, { at: now, data });

            //Once a day, sweep out old answers so the cache never grows forever
            const last_sweep = (await storage.get("swept")) ?? 0;
            if (now - last_sweep > 24 * 60 * 60 * 1000) {
                await storage.put("swept", now);
                const all = await storage.list({ prefix: "r:" });
                const old = [...all].filter(([, entry]) => now - (entry?.at ?? 0) > max_age).map(([k]) => k);
                for (let i = 0; i < old.length; i += 128) await storage.delete(old.slice(i, i + 128));
            }

            return Response.json({ ok: true });
        }

        return Response.json({ error: "not_found" }, { status: 404 });
    }
}
