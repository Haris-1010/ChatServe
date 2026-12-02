import { createHash, timingSafeEqual } from 'node:crypto';
import { mkdir, readFile, unlink, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { join, resolve } from 'node:path';
import qrCode from 'qrcode';
import whatsapp from 'whatsapp-web.js';

const { Client, LocalAuth, MessageMedia } = whatsapp;
const secret = process.env.BRIDGE_SECRET;
if (!secret || secret.length < 32) throw new Error('Set BRIDGE_SECRET to the same generated secret as LinkedWhatsApp__SharedSecret.');
const backend = new URL(process.env.CHATSERVE_URL ?? 'http://127.0.0.1:5040');
if (!['http:', 'https:'].includes(backend.protocol) || backend.username || backend.password)
  throw new Error('Set CHATSERVE_URL to the ChatServe server URL.');

const dataDir = resolve(process.env.BRIDGE_DATA_DIR ?? './session-data');
const receiptsDir = join(dataDir, 'sent-alerts');
await mkdir(receiptsDir, { recursive: true, mode: 0o700 });
const secretHash = createHash('sha256').update(`Bearer ${secret}`).digest();
const sessions = new Map();
const attempts = new Map();
const maxAudio = 16 * 1024 * 1024;
const directChat = /^\d+@(c\.us|s\.whatsapp\.net|lid)$/;
const groupChat = /^[\d-]+@g\.us$/;
const phoneNumber = /^\d{6,15}$/;
const useContainerIsolation = process.env.BRIDGE_CHROMIUM_NO_SANDBOX === 'true';
let syncTimer;
let stopping = false;

class RequestError extends Error {
  constructor(status, message) { super(message); this.status = status; }
}

async function api(path, method = 'GET', body = undefined) {
  const response = await fetch(new URL(`/api/internal/linked-whatsapp/${path}`, backend), {
    method,
    redirect: 'error',
    headers: { Authorization: `Bearer ${secret}`, 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal: AbortSignal.timeout(method === 'POST' ? 180_000 : 15_000),
  });
  if (!response.ok) throw new RequestError(response.status, `ChatServe returned HTTP ${response.status}.`);
  return response.status === 204 ? null : response.json();
}

function status(session) {
  return { state: session?.state ?? 'not-linked', qr: session?.qr ?? null, phone: session?.phone ?? null };
}

function startSession(id) {
  const client = new Client({
    authStrategy: new LocalAuth({ clientId: `restaurant-${id}`, dataPath: dataDir }),
    webVersionCache: { type: 'local', path: join(dataDir, 'web-cache') },
    authTimeoutMs: 60_000,
    ...(useContainerIsolation && {
      puppeteer: {
        args: ['--no-sandbox', '--disable-dev-shm-usage'],
        executablePath: process.env.PUPPETEER_EXECUTABLE_PATH,
        env: { HOME: process.env.HOME, PATH: process.env.PATH, LANG: process.env.LANG },
      },
    }),
  });
  const session = {
    id, client, state: 'connecting', qr: null, phone: null, activeSince: 0,
    startedAt: Date.now(), recoveryAt: 0, pending: new Set(), accepted: new Set(),
    chatsByPhone: new Map(), chatWork: new Map(), sentAlerts: new Set(),
  };
  sessions.set(id, session);
  const current = () => sessions.get(id) === session;
  client.on('qr', async value => {
    const image = await qrCode.toDataURL(value, { width: 360, margin: 3 }).catch(() => null);
    if (!current() || session.state === 'connected') return;
    session.qr = image;
    session.state = image ? 'qr' : 'disconnected';
  });
  client.on('authenticated', () => {
    if (current()) { session.qr = null; session.state = 'connecting'; }
  });
  client.on('ready', () => {
    if (!current()) return;
    session.qr = null;
    session.phone = client.info?.wid?.user ?? null;
    const duplicate = session.phone && [...sessions.values()].some(other =>
      other !== session && other.state === 'connected' && other.phone === session.phone);
    session.state = duplicate ? 'duplicate-number' : 'connected';
    session.recoveryAt = 0;
  });
  const disconnected = () => {
    if (!current()) return;
    session.qr = null;
    session.state = 'disconnected';
    attempts.set(id, Date.now());
  };
  client.on('auth_failure', disconnected);
  client.on('disconnected', disconnected);
  client.on('message', message => {
    void forward(session, message).catch(() => { session.recoveryAt = 0; });
  });
  void client.initialize().catch(error => {
    disconnected();
    if (!current()) return;
    const reason = /sandbox|namespace/i.test(String(error)) ? ' Chromium could not start its sandbox.' : '';
    console.warn(`Restaurant ${id}: browser failed to start or link.${reason}`);
  });
  return session;
}

async function stopSession(id, unlinkPhone = false) {
  const session = sessions.get(id);
  if (!session) {
    if (unlinkPhone) throw new RequestError(409, 'Remove the linked device from the restaurant phone.');
    return;
  }
  sessions.delete(id);
  if (unlinkPhone && ['connected', 'duplicate-number'].includes(session.state)) {
    try { await session.client.logout(); }
    catch (error) { await session.client.destroy().catch(() => {}); throw error; }
  } else {
    await session.client.destroy().catch(() => {});
    if (unlinkPhone) throw new RequestError(409, 'Remove the linked device from the restaurant phone.');
  }
}

async function phoneFor(session, jid) {
  if (!jid.endsWith('@lid')) return jid.split('@')[0];
  const [identity] = await session.client.getContactLidAndPhone([jid]);
  return typeof identity?.pn === 'string' ? identity.pn.split('@')[0] : null;
}

async function forward(session, message) {
  const id = message.id?._serialized;
  const chat = message.from;
  const type = message.type === 'chat' ? 'text' : ['ptt', 'audio'].includes(message.type) ? 'audio' : null;
  if (!session.activeSince || session.state !== 'connected' || message.fromMe || !id || !chat || !directChat.test(chat) || !type) return;
  if (message.timestamp * 1000 < Math.max(session.activeSince, Date.now() - 30 * 60_000)) return;
  if (session.accepted.has(id) || session.pending.has(id) || session.pending.size >= 200) return;

  session.pending.add(id);
  const previous = session.chatWork.get(chat) ?? Promise.resolve();
  const work = previous.then(async () => {
    if (sessions.get(session.id) !== session || !session.activeSince || session.state !== 'connected') return;
    const from = await phoneFor(session, chat);
    if (!from || !phoneNumber.test(from)) return;
    session.chatsByPhone.set(from, chat);
    if (session.chatsByPhone.size > 2000) session.chatsByPhone.delete(session.chatsByPhone.keys().next().value);
    await api(`sessions/${session.id}/messages`, 'POST', {
      id, from, type, text: type === 'text' ? message.body?.slice(0, 4096) : null,
      timestamp: new Date(message.timestamp * 1000).toISOString(),
    });
    session.accepted.add(id);
    if (session.accepted.size > 5000) session.accepted.delete(session.accepted.values().next().value);
  });
  // Keep the chat ordered after a failure while allowing the failed message to be recovered later.
  const chain = work.catch(() => {});
  session.chatWork.set(chat, chain);
  try { await work; }
  finally {
    session.pending.delete(id);
    if (session.chatWork.get(chat) === chain) session.chatWork.delete(chat);
  }
}

async function recoverUnread(session) {
  const chats = (await session.client.getChats()).filter(chat => !chat.isGroup && chat.unreadCount > 0
    && directChat.test(chat.id?._serialized ?? '')).slice(0, 30);
  for (const chat of chats) {
    const messages = await chat.fetchMessages({ limit: Math.min(chat.unreadCount + 5, 25) });
    messages.sort((a, b) => a.timestamp - b.timestamp);
    const lastSent = messages.findLastIndex(message => message.fromMe);
    const unread = messages.slice(lastSent + 1).slice(-chat.unreadCount);
    for (const message of unread) await forward(session, message);
  }
}

async function drainAlerts(session, groupId) {
  const orders = await api(`sessions/${session.id}/alerts`);
  for (const order of orders) {
    if (sessions.get(session.id) !== session || session.state !== 'connected' || order.groupId !== groupId || !groupChat.test(groupId)) return;
    const receipt = join(receiptsDir, `${session.id}-${order.id}`);
    const alreadySent = session.sentAlerts.has(order.id) || await readFile(receipt).then(() => true, error => {
      if (error.code === 'ENOENT') return false;
      throw error;
    });
    if (!alreadySent) {
      await session.client.sendMessage(groupId, order.text, { sendSeen: false });
      session.sentAlerts.add(order.id);
      await writeFile(receipt, 'sent\n', { mode: 0o600 });
    }
    await api(`sessions/${session.id}/alerts/${order.id}/sent`, 'POST');
    session.sentAlerts.delete(order.id);
    await unlink(receipt).catch(error => { if (error.code !== 'ENOENT') throw error; });
  }
}

async function reconcile() {
  try {
    const configured = await api('sessions');
    const wanted = new Set(configured.map(item => item.id));
    for (const id of sessions.keys()) if (!wanted.has(id)) await stopSession(id);
    for (const entry of configured) {
      let session = sessions.get(entry.id);
      if (session?.state === 'disconnected' && Date.now() - (attempts.get(entry.id) ?? session.startedAt) > 30_000) {
        await stopSession(entry.id);
        session = undefined;
      }
      session ??= startSession(entry.id);
      session.activeSince = entry.activeSince ? Math.floor(Date.parse(entry.activeSince) / 1000) * 1000 : 0;
      if (!session.activeSince || session.state !== 'connected') continue;
      if (entry.groupId && !session.alertTask) {
        session.alertTask = drainAlerts(session, entry.groupId)
          .catch(() => { console.warn(`Restaurant ${entry.id}: kitchen alert delivery will retry.`); })
          .finally(() => { session.alertTask = null; });
      }
      if (!session.recoveryTask && Date.now() >= session.recoveryAt) {
        session.recoveryAt = Date.now() + 30_000;
        session.recoveryTask = recoverUnread(session).catch(() => {}).finally(() => { session.recoveryTask = null; });
      }
    }
  } catch {
    // Leave existing sessions intact on a temporary API outage.
  } finally {
    if (!stopping) syncTimer = setTimeout(reconcile, 4000);
  }
}

async function readJson(request, limit = 24 * 1024) {
  const chunks = [];
  let bytes = 0;
  for await (const chunk of request) {
    bytes += chunk.length;
    if (bytes > limit) throw new RequestError(413, 'Request too large.');
    chunks.push(chunk);
  }
  try { return JSON.parse(Buffer.concat(chunks).toString('utf8')); }
  catch { throw new RequestError(400, 'Invalid JSON.'); }
}

function json(response, code, body) {
  response.writeHead(code, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
  response.end(JSON.stringify(body));
}

async function route(request, response) {
  if (request.url === '/health' && request.method === 'GET') return json(response, 200, { ok: true });
  const hash = createHash('sha256').update(request.headers.authorization ?? '').digest();
  if (!timingSafeEqual(hash, secretHash)) return json(response, 401, { error: 'Unauthorized.' });
  const match = /^\/sessions\/(\d{1,10})(?:\/(groups|messages|media|images))?$/.exec(request.url ?? '');
  if (!match) return json(response, 404, { error: 'Unknown endpoint.' });
  const id = Number(match[1]);
  const action = match[2];
  const session = sessions.get(id);
  if (!action && request.method === 'GET') return json(response, 200, status(session));
  if (!action && request.method === 'POST') {
    if (session?.state === 'disconnected') await stopSession(id);
    return json(response, 200, status(sessions.get(id) ?? startSession(id)));
  }
  if (!action && request.method === 'DELETE') {
    await stopSession(id, true);
    return json(response, 200, { ok: true });
  }
  if (!session || session.state !== 'connected') throw new RequestError(409, 'Connect the WhatsApp phone first.');

  if (action === 'groups' && request.method === 'GET') {
    const chats = await session.client.getChats();
    return json(response, 200, chats.filter(chat => chat.isGroup && !chat.isReadOnly
      && groupChat.test(chat.id?._serialized ?? '')).map(chat => ({ id: chat.id._serialized, name: chat.name })));
  }
  if (['messages', 'images'].includes(action) && request.method === 'POST') {
    const isImage = action === 'images';
    const { to, text, data, mimeType, caption } = await readJson(request, isImage ? 3 * 1024 * 1024 : undefined);
    if (typeof to !== 'string' || !phoneNumber.test(to) || (!isImage && (typeof text !== 'string' || !text.trim())))
      throw new RequestError(400, 'Invalid recipient or message.');
    if (isImage && (typeof caption !== 'string' || typeof data !== 'string' || !['image/png', 'image/jpeg'].includes(mimeType)
        || !data || Buffer.byteLength(data, 'base64') > 2 * 1024 * 1024))
      throw new RequestError(400, 'Invalid product photo.');
    const chatId = session.chatsByPhone.get(to) ?? (await session.client.getNumberId(to))?._serialized;
    if (!chatId || !directChat.test(chatId)) throw new RequestError(404, 'WhatsApp number could not be found.');
    const content = isImage ? new MessageMedia(mimeType, data, mimeType === 'image/png' ? 'product.png' : 'product.jpg') : text.slice(0, 4096);
    const sent = await session.client.sendMessage(chatId, content, { sendSeen: false, ...(isImage && { caption: caption.slice(0, 1024) }) });
    return json(response, 200, { id: sent?.id?._serialized ?? null });
  }
  if (action === 'media' && request.method === 'POST') {
    const { id: messageId } = await readJson(request);
    if (typeof messageId !== 'string' || messageId.length > 180) throw new RequestError(400, 'Invalid message ID.');
    const message = await session.client.getMessageById(messageId);
    if (!message?.hasMedia || message.fromMe || !directChat.test(message.from ?? '') || !['ptt', 'audio'].includes(message.type))
      throw new RequestError(404, 'Voice note not available.');
    const media = await message.downloadMedia();
    if (!media?.data || media.data.length > Math.ceil(maxAudio / 3) * 4) throw new RequestError(413, 'Voice note unavailable or too large.');
    const audio = Buffer.from(media.data, 'base64');
    if (audio.length > maxAudio) throw new RequestError(413, 'Voice note too large.');
    response.writeHead(200, { 'Content-Type': media.mimetype ?? 'audio/ogg', 'Content-Length': audio.length, 'Cache-Control': 'no-store' });
    response.end(audio);
    return;
  }
  return json(response, 405, { error: 'Unsupported request.' });
}

const server = createServer((request, response) => {
  void route(request, response).catch(error => {
    if (!response.headersSent) json(response, error instanceof RequestError ? error.status : 503,
      { error: error instanceof RequestError ? error.message : 'WhatsApp connector is temporarily unavailable.' });
    else response.destroy();
  });
});
const port = Number(process.env.BRIDGE_PORT ?? process.env.PORT ?? 5081);
server.listen(port, process.env.BRIDGE_HOST ?? '127.0.0.1', () => {
  console.log(`ChatServe WhatsApp connector on port ${port}.`);
  void reconcile();
});

async function shutdown() {
  if (stopping) return;
  stopping = true;
  clearTimeout(syncTimer);
  server.close();
  await Promise.allSettled([...sessions.keys()].map(id => stopSession(id)));
  process.exit(0);
}
process.on('SIGINT', shutdown);
process.on('SIGTERM', shutdown);
