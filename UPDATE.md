# Publishing an update (Microsoft Store)

The app checks this file on your domain (not GitHub):

**https://friendchatzone.com/updates/fcz-broadcaster.json**

## When you ship a new Store release

1. Upload the new MSIX to Partner Center and submit.
2. Upload / overwrite this JSON on your server at the path above.

```json
{
  "version": "2.3.0",
  "title": "FCZ Broadcaster 2.3.0 is ready",
  "notes": "What’s new: …",
  "storeUrl": "ms-windows-store://search/?query=FCZ%20Broadcaster",
  "webUrl": "https://friendchatzone.com"
}
```

- Set `"version"` higher than the version users already have (e.g. current app is `2.3.0` → use `2.3.1`).
- Optional: put your exact Store product deep link in `"storeUrl"` once you have the ProductId from Partner Center.

## What users see

On next launch (~2.5s later), a toast appears: **Update now** / **Later**.  
**Update now** opens the Microsoft Store.  
**Later** skips that version until you publish a newer one.

## Server tip

Serve the file as `application/json` (or plain text). Make sure HTTPS works and the file is publicly reachable (no login).
