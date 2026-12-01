# ChatServe WhatsApp Web setup

## Order ka flow

1. Restaurant owner ek baar ChatServe mein QR scan karta hai. Customer seedha restaurant ke existing WhatsApp number par message karta hai.
2. Text Claude tak jata hai. Voice note ko OpenAI pehle text mein badalta hai, phir Claude us text par reply karta hai. Bot WhatsApp par text reply bhejta hai.
3. Customer order confirm karta hai. Order ChatServe ke **Orders** mein save hota hai. Kitchen group mein order number, items aur total ka message jata hai. Dashboard mein bell ka sound chahiye to bell khol kar **Enable sound** dabayen.

## Pehli baar server chalana

Windows par ChatServe ke existing PostgreSQL setup ke saath Node.js 22+ aur Chrome ya Edge chahiye. Neeche dono terminals repo ke root se shuru karein. Local URLs ke liye example mein `5040` API ka port aur `5081` connector ka port hai.

**Terminal 1 — API**

```powershell
$bridgeSecret = node -e "process.stdout.write(require('node:crypto').randomBytes(32).toString('hex'))"
Set-Clipboard -Value $bridgeSecret
$env:LinkedWhatsApp__SharedSecret = $bridgeSecret
$env:LinkedWhatsApp__BridgeUrl = 'http://127.0.0.1:5081'
dotnet run --project src/ChatServe.Api --urls http://127.0.0.1:5040
```

Terminal 1 mein project ke usual database settings bhi available honi chahiye. API startup par database migration apply hoti hai. Generated secret clipboard par aa jayega. Usay private rakhein aur wahi value `BRIDGE_SECRET` mein lagayen. API dobara start karte waqt wahi secret use karein.

**Terminal 2 — WhatsApp connector**

```powershell
Set-Location whatsapp-bridge
Copy-Item .env.example .env
notepad .env
```

`.env` mein `BRIDGE_SECRET` ko Terminal 1 mein generate hui value se fill karein. `CHATSERVE_URL` mein running API ka address lagayen. `PUPPETEER_EXECUTABLE_PATH` wali line uncomment karke Chrome ya Edge ka installed path dein, misal ke taur par `C:/Program Files/Google/Chrome/Application/chrome.exe`.

```powershell
$env:PUPPETEER_SKIP_DOWNLOAD = '1'
npm ci
npm start
```

Dashboard build aur login ke liye project README follow karein. Windows par `npm ci` invoke karne mein PowerShell execution policy ka issue aaye to `npm.cmd ci` aur `npm.cmd start` use karein. [ChatServe README](../README.md)

## Owner ka setup

1. ChatServe dashboard mein sahi branch select karein aur **Connect WhatsApp → Show QR code** kholein.
2. Restaurant phone par **WhatsApp → Linked devices → Link a device** khol kar screen ka QR scan karein. Har branch apna number use kare.
3. **Enable WhatsApp replies** dabayen. Group alerts ke liye kitchen group choose karein aur **Save group** dabayen. Direct alerts ke liye **Staff WhatsApp numbers** mein country code ke saath ek ya zyada numbers save karein. Group aur individual numbers dono use ho sakte hain.
4. Reply ke liye existing **Anthropic API key** ka use hota hai. Voice notes ke liye admin **Settings → Voice notes** mein separate **OpenAI API key** save kare. Default speech-to-text model `gpt-transcribe` hai. Agar pehle `whisper-1` explicitly save kiya tha to model setting bhi update karein. [OpenAI speech-to-text guide](https://developers.openai.com/api/docs/guides/speech-to-text)
5. Alag phone se restaurant ko text aur voice note bhejein. Order confirm karein, phir **Orders**, browser bell aur kitchen group message check karein.

## Internet ya connection chala jaye to

- Restaurant phone online ho to staff WhatsApp mein khud replies de sakta hai. Connector aur ChatServe API online hon to bot kaam karta hai, is liye client ko live dene ke liye dono services hamesha chalni chahiye.
- Connector restart par `session-data` se link restore karne ki koshish karta hai. WhatsApp link expire ya remove ho jaye to dashboard se naya QR scan karein. Internet wapas aane par connector recent unread chats, zyada se zyada pichhle 30 minutes, dobara check karta hai. Staff jin chats ka jawab de chuka ho ya jinhen read kar chuka ho unhen staff khud review kare.
- Saved orders ke kitchen alerts connection wapas aane par retry hote hain. Outage ke dauran urgent orders dashboard mein check karein.
- `session-data` mein linked device login save hota hai. Is directory ko private persistent storage par rakhein aur ek hi connector instance se use karein. `.env` aur `session-data` Git mein ignore hain. Connector port private rakhein.
- WhatsApp Web mode unofficial linked-device automation hai. Client rollout se pehle test number par pairing, orders aur reconnect verify karein. [WhatsApp Web library documentation](https://docs.wwebjs.dev/Client.html)
