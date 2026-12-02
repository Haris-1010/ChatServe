import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE } from '../../environments';

// ---------- Types (match the backend JSON) ----------

export type OrderStatus = 'PendingConfirmation' | 'Confirmed' | 'Preparing' | 'OutForDelivery' | 'Completed' | 'Cancelled';
export type OrderType = 'Delivery' | 'Takeaway' | 'DineIn';
export type BookingStatus = 'Requested' | 'Confirmed' | 'Cancelled';
export type ChatRole = 'Customer' | 'Bot' | 'Staff';

export type BusinessType = 'Restaurant' | 'Shop' | 'Services' | 'Other';

export interface RestaurantSummary {
  id: number; name: string; whatsAppPhoneNumberId: string; isBotEnabled: boolean;
  organizationId: number; organizationName: string;
  businessType: BusinessType; takesOrders: boolean; takesBookings: boolean;
}

/** The words the dashboard uses for each kind of business. */
export function termsFor(type: BusinessType | null | undefined) {
  switch (type) {
    case 'Shop': return { place: 'Shop', items: 'Products', item: 'Product', icon: '🛍️', bookings: 'Bookings' };
    case 'Services': return { place: 'Business', items: 'Services', item: 'Service', icon: '💼', bookings: 'Appointments' };
    case 'Other': return { place: 'Business', items: 'Products & services', item: 'Item', icon: '📦', bookings: 'Bookings' };
    default: return { place: 'Restaurant', items: 'Menu', item: 'Dish', icon: '🍛', bookings: 'Bookings' };
  }
}

export interface RestaurantProfile {
  id: number; name: string; whatsAppPhoneNumberId: string; isBotEnabled: boolean;
  botTone: string | null; address: string | null; timings: string | null; deliveryAreas: string | null;
  minimumOrder: number | null; paymentMethods: string | null; extraInfo: string | null;
  currency: string; staffWhatsAppNumber: string | null;
  businessType: BusinessType; businessDescription: string | null; takesOrders: boolean; takesBookings: boolean;
}

export interface MenuItem { id: number; category: string; name: string; description: string | null; price: number; isAvailable: boolean; sortOrder: number; hasPhoto: boolean; }
export interface OrderAlert { id: number; customerName: string; type: OrderType; confirmedAt: string; }
export interface Deal { id: number; name: string; details: string; price: number; isActive: boolean; }
export interface Faq { id: number; question: string; answer: string; }
export interface Zone { id: number; name: string; charge: number; isActive: boolean; }

export interface OrderItem { id: number; name: string; unitPrice: number; quantity: number; lineTotal: number; note: string | null; }
export interface Order {
  id: number; status: OrderStatus; type: OrderType; customerId: number; customerName: string; phone: string;
  deliveryAddress: string | null; deliveryArea: string | null; paymentMethod: string | null; notes: string | null;
  subtotal: number; deliveryCharge: number; total: number;
  createdAt: string; updatedAt: string; confirmedAt: string | null; items: OrderItem[];
  receivedAt: string | null; rating: number | null; feedbackComment: string | null; feedbackAt: string | null;
}

export interface FeedbackEntry {
  id: number; customerName: string; phone: string; type: OrderType; total: number; rating: number;
  feedbackComment: string | null; feedbackAt: string; receivedAt: string | null; createdAt: string; items: string[];
}
export interface FeedbackReport {
  count: number; average: number | null; stars: { stars: number; count: number }[]; withComment: number;
  deliveredOrders: number; received: number; feedback: FeedbackEntry[];
}

export interface Booking {
  id: number; customerName: string; phone: string; bookingTime: string; people: number;
  notes: string | null; status: BookingStatus; createdAt: string;
}

export interface Customer {
  id: number; phone: string; name: string | null; firstSeenAt: string; lastMessageAt: string;
  botPausedUntil: string | null; orders: number; totalSpent: number; messages: number; isSimulated: boolean;
}

export interface Conversation {
  id: number; phone: string; name: string | null; lastMessageAt: string; botPausedUntil: string | null;
  lastRole: ChatRole | null; lastText: string | null; isSimulated: boolean;
}

export interface ChatMessage {
  id: number; role: ChatRole; text: string; createdAt: string;
  inputTokens: number | null; outputTokens: number | null; cacheReadTokens: number | null;
}

export interface Overview {
  ordersToday: number; revenueToday: number; activeOrders: number; awaitingConfirmation: number;
  customers: number; chatsToday: number; botRepliesToday: number; inputTokensToday: number; outputTokensToday: number;
  pausedChats: number; upcomingBookings: number; ratingCount30Days: number; averageRating30Days: number | null;
  repliesThisMonth: number; monthlyReplyLimit: number | null; repliesLeft: number | null;
  recentOrders: { id: number; customerName: string; status: OrderStatus; type: OrderType; total: number; createdAt: string }[];
}

export interface StatusCheck { name: string; state: 'ok' | 'warn' | 'error'; message: string; }
export interface Status { checks: StatusCheck[]; webhookUrl: string; environment: string; }

export interface Setting {
  key: string; group: string; label: string; kind: 'text' | 'secret' | 'bool' | 'number' | 'select' | 'textarea' | 'decimal';
  help: string; options: string[] | null; value: string | null; isSet: boolean; hint: string | null;
  source: 'dashboard' | 'config' | 'default';
}
export interface SettingsResponse { settings: Setting[]; webhookUrl: string; database: string; }
export interface TestResult { ok: boolean; message: string; }

export type Role = 'admin' | 'owner';
export interface Me { username: string; role: Role; organizationId: number | null; organizationName: string | null; }

/** Admin "All clients" page: every client (organization) with its branches, today's numbers and logins. */
export interface ClientBranch {
  id: number; name: string; whatsAppPhoneNumberId: string; isBotEnabled: boolean;
  ordersToday: number; salesToday: number; activeOrders: number; chatsToday: number; lastMessageAt: string | null;
}
export interface ClientLogin { id: number; username: string; lastLoginAt: string | null; }
export interface Client {
  id: number; name: string; isActive: boolean; createdAt: string;
  ordersToday: number; salesToday: number; chatsToday: number;
  restaurants: ClientBranch[]; users: ClientLogin[];
}
export interface ClientsResponse {
  totals: { clientCount: number; activeClients: number; restaurants: number; ordersToday: number; salesToday: number; chatsToday: number };
  clients: Client[];
}
export interface NewClient {
  name: string; restaurantName?: string; whatsAppPhoneNumberId?: string; username?: string; password?: string;
}

export interface ReplyOption { id: string; title: string; description: string | null; }
export interface ReplyButtons { options: ReplyOption[]; listButton: string | null; header: string | null; footer: string | null; }
export interface SimulatorResult {
  phone: string; reply: string | null; note: string | null; staffAlerts: string[]; usedAi: boolean; milliseconds: number;
  buttons: ReplyButtons | null;
}

// ---------- Labels ----------

export const ORDER_STATUS_LABEL: Record<OrderStatus, string> = {
  PendingConfirmation: 'Awaiting confirmation',
  Confirmed: 'New (confirmed)',
  Preparing: 'Preparing',
  OutForDelivery: 'Out for delivery',
  Completed: 'Completed',
  Cancelled: 'Cancelled',
};

export const ORDER_TYPE_LABEL: Record<OrderType, string> = { Delivery: 'Delivery', Takeaway: 'Takeaway', DineIn: 'Dine-in' };

// ---------- API ----------

export interface UsageLine {
  replies: number; inputTokens: number; outputTokens: number; cacheReadTokens: number; cacheWriteTokens: number;
  costUsd: number; costPkr: number;
}
export interface UsageClient {
  id: number; name: string; isActive: boolean; monthlyReplyLimit: number | null; remainingReplies: number | null;
  packageReplies: number | null; extraReplies: number;
  percent: number | null; warning: boolean; overLimit: boolean; usage: UsageLine;
  totalTokens: number; avgTokensPerReply: number; avgCostPkrPerReply: number; sharePercent: number | null;
  repliesPerDay: number; projectedReplies: number;
  daily: { date: string; usage: UsageLine }[];
  restaurants: { id: number; name: string; usage: UsageLine }[];
}
export type ReplyRequestKind = 'TopUp' | 'Package';
export interface ReplyRequest {
  id: number; organizationId: number; clientName: string; requestedBy: string; replies: number; kind: ReplyRequestKind;
  note: string | null; status: 'Pending' | 'Approved' | 'Rejected'; approvedReplies: number | null; adminNote: string | null;
  createdAt: string; decidedAt: string | null;
}
export interface UsageCredit {
  balanceUsd: number; setAt: string; spentUsd: number; spentTokens: number; remainingUsd: number; remainingPkr: number;
  percent: number; tokensLeft: number | null; repliesLeft: number | null;
}
export interface UsageReport {
  month: string; showCost: boolean; pkrPerUsd: number; warnAtPercent: number; total: UsageLine; credit: UsageCredit | null;
  clients: UsageClient[];
}

export type WhatsAppMode = 'CloudApi' | 'Coexistence';
export interface WhatsAppConnection {
  restaurantId: number; phoneNumberId: string; mode: WhatsAppMode; whatsAppBusinessAccountId: string | null; hasOwnToken: boolean;
  connectedAt: string | null; historySyncRequestedAt: string | null; historyMessagesImported: number;
  pauseBotOnPhoneReply: boolean; lastPhoneReplyAt: string | null;
}
export interface SignupConfig { appId: string; configId: string; graphApiVersion: string; ready: boolean; missing: string[]; }
export interface ConnectStep { name: string; ok: boolean; message: string; }
export interface ConnectResult { ok: boolean; steps: ConnectStep[]; connection: WhatsAppConnection; }
export interface ConnectRequest { code: string; wabaId: string; phoneNumberId: string | null; mode: WhatsAppMode; pin?: string; }
export interface ConnectionUpdate { mode: WhatsAppMode; whatsAppBusinessAccountId: string | null; accessToken: string | null; pauseBotOnPhoneReply: boolean; }

export interface Training { text: string | null; maxLength: number; }
export interface BotRules { instructions: string | null; welcomeMessage: string | null; maxLength: number; }
export interface TrainingFile { fileName: string; text?: string; imageBase64?: string; mediaType?: string; }

export interface LinkedWhatsAppStatus {
  configured: boolean; linkedWhatsAppRequested: boolean; active: boolean; groupId: string | null;
  staffNumbers: string | null;
  state: string; qr: string | null; phone: string | null; voiceConfigured: boolean;
}
export interface LinkedWhatsAppGroup { id: string; name: string; }

@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);

  private get<T>(url: string, params?: Record<string, string | number | boolean | undefined>) {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(params ?? {})) if (v !== undefined && v !== '') p = p.set(k, String(v));
    return firstValueFrom(this.http.get<T>(API_BASE + url, { params: p }));
  }
  private post<T>(url: string, body: unknown = {}) { return firstValueFrom(this.http.post<T>(API_BASE + url, body)); }
  private put<T>(url: string, body: unknown) { return firstValueFrom(this.http.put<T>(API_BASE + url, body)); }
  private del(url: string) { return firstValueFrom(this.http.delete<void>(API_BASE + url)); }

  login(username: string, password: string) { return this.post<{ accessToken: string }>('/api/auth/login', { username, password }); }
  me() { return this.get<Me>('/api/me'); }
  changePassword(currentPassword: string, newPassword: string) { return this.post<void>('/api/me/password', { currentPassword, newPassword }); }

  clients() { return this.get<ClientsResponse>('/api/clients'); }
  createClient(c: NewClient) { return this.post<{ id: number; restaurantId: number | null }>('/api/clients', c); }
  updateClient(id: number, name: string, isActive: boolean) { return this.put<void>(`/api/clients/${id}`, { name, isActive }); }
  deleteClient(id: number) { return this.del(`/api/clients/${id}`); }
  moveRestaurant(rid: number, organizationId: number) { return this.put<void>(`/api/restaurants/${rid}/client`, { organizationId }); }

  createUser(username: string, password: string, organizationId: number) { return this.post<{ id: number }>('/api/users', { username, password, organizationId }); }
  resetUserPassword(id: number, password: string) { return this.put<void>(`/api/users/${id}/password`, { password }); }
  deleteUser(id: number) { return this.del(`/api/users/${id}`); }

  status() { return this.get<Status>('/api/status'); }
  settings() { return this.get<SettingsResponse>('/api/settings'); }
  saveSettings(values: Record<string, string | null>) { return this.put<void>('/api/settings', { values }); }
  testWhatsApp() { return this.post<TestResult>('/api/settings/test/whatsapp'); }
  testAi() { return this.post<TestResult>('/api/settings/test/ai'); }

  restaurants() { return this.get<RestaurantSummary[]>('/api/restaurants'); }
  createRestaurant(name: string, whatsAppPhoneNumberId: string, organizationId?: number) {
    return this.post<{ id: number; organizationId: number }>('/api/restaurants', { name, whatsAppPhoneNumberId, organizationId });
  }
  restaurant(rid: number) { return this.get<RestaurantProfile>(`/api/restaurants/${rid}`); }
  saveRestaurant(rid: number, p: RestaurantProfile) { return this.put<RestaurantProfile>(`/api/restaurants/${rid}`, p); }
  usage(month?: string) { return this.get<UsageReport>('/api/usage', month ? { month } : undefined); }
  setCredit(balanceUsd: number | null) { return this.put<void>('/api/usage/credit', { balanceUsd }); }
  replyRequests() { return this.get<ReplyRequest[]>('/api/reply-requests'); }
  requestReplies(replies: number, kind: ReplyRequestKind, note: string) { return this.post<ReplyRequest>('/api/reply-requests', { replies, kind, note }); }
  withdrawRequest(id: number) { return this.del(`/api/reply-requests/${id}`); }
  approveRequest(id: number, replies: number, adminNote: string) { return this.post<void>(`/api/reply-requests/${id}/approve`, { replies, adminNote }); }
  rejectRequest(id: number, adminNote: string) { return this.post<void>(`/api/reply-requests/${id}/reject`, { adminNote }); }
  topUp(clientId: number, replies: number) { return this.post<void>(`/api/clients/${clientId}/topup`, { replies }); }
  setReplyLimit(clientId: number, monthlyReplyLimit: number | null) { return this.put<{ id: number; monthlyReplyLimit: number | null }>(`/api/clients/${clientId}/limit`, { monthlyReplyLimit }); }
  signupConfig() { return this.get<SignupConfig>('/api/whatsapp/signup-config'); }
  whatsAppConnection(rid: number) { return this.get<WhatsAppConnection>(`/api/restaurants/${rid}/whatsapp`); }
  updateWhatsAppConnection(rid: number, u: ConnectionUpdate) { return this.put<WhatsAppConnection>(`/api/restaurants/${rid}/whatsapp`, u); }
  connectWhatsApp(rid: number, r: ConnectRequest) { return this.post<ConnectResult>(`/api/restaurants/${rid}/whatsapp/connect`, r); }
  syncWhatsAppHistory(rid: number) { return this.post<ConnectResult>(`/api/restaurants/${rid}/whatsapp/sync`); }
  testRestaurantWhatsApp(rid: number) { return this.post<TestResult>(`/api/restaurants/${rid}/whatsapp/test`); }
  linkedWhatsApp(rid: number) { return this.get<LinkedWhatsAppStatus>(`/api/restaurants/${rid}/linked-whatsapp`); }
  pairLinkedWhatsApp(rid: number) { return this.post<void>(`/api/restaurants/${rid}/linked-whatsapp/pair`); }
  enableLinkedWhatsApp(rid: number) { return this.post<void>(`/api/restaurants/${rid}/linked-whatsapp/enable`); }
  linkedWhatsAppGroups(rid: number) { return this.get<LinkedWhatsAppGroup[]>(`/api/restaurants/${rid}/linked-whatsapp/groups`); }
  saveLinkedWhatsAppGroup(rid: number, groupId: string | null) { return this.put<void>(`/api/restaurants/${rid}/linked-whatsapp/group`, { groupId }); }
  saveLinkedWhatsAppStaffNumbers(rid: number, staffNumbers: string) {
    return this.put<{staffNumbers: string | null}>(`/api/restaurants/${rid}/linked-whatsapp/staff-numbers`, { staffNumbers });
  }
  disconnectLinkedWhatsApp(rid: number) {
    return firstValueFrom(this.http.delete<{ message: string }>(`${API_BASE}/api/restaurants/${rid}/linked-whatsapp`));
  }
  training(rid: number) { return this.get<Training>(`/api/restaurants/${rid}/training`); }
  saveTraining(rid: number, text: string) { return this.put<Training>(`/api/restaurants/${rid}/training`, { text }); }
  botRules(rid: number) { return this.get<BotRules>(`/api/restaurants/${rid}/bot-rules`); }
  saveBotRules(rid: number, instructions: string, welcomeMessage: string) {
    return this.put<BotRules>(`/api/restaurants/${rid}/bot-rules`, { instructions, welcomeMessage });
  }
  /** "The bot said X, it should have said Y": saved as a rule. */
  correctBot(rid: number, customerMessage: string | null, botReply: string, betterReply: string) {
    return this.post<BotRules>(`/api/restaurants/${rid}/bot-rules/correction`, { customerMessage, botReply, betterReply });
  }
  importTraining(rid: number, file: TrainingFile) { return this.post<{ text: string }>(`/api/restaurants/${rid}/training/import`, file); }

  /** Menu, deals, FAQs, zones: the same CRUD endpoints for each. */
  list<T>(rid: number, kind: 'menu' | 'deals' | 'faqs' | 'zones') { return this.get<T[]>(`/api/restaurants/${rid}/${kind}`); }
  create<T>(rid: number, kind: 'menu' | 'deals' | 'faqs' | 'zones', body: unknown) { return this.post<T>(`/api/restaurants/${rid}/${kind}`, body); }
  update<T>(rid: number, kind: 'menu' | 'deals' | 'faqs' | 'zones', id: number, body: unknown) { return this.put<T>(`/api/restaurants/${rid}/${kind}/${id}`, body); }
  remove(rid: number, kind: 'menu' | 'deals' | 'faqs' | 'zones', id: number) { return this.del(`/api/restaurants/${rid}/${kind}/${id}`); }
  saveMenuPhoto(rid: number, id: number, file: File) { return this.put<void>(`/api/restaurants/${rid}/menu/${id}/photo`, file); }
  removeMenuPhoto(rid: number, id: number) { return this.del(`/api/restaurants/${rid}/menu/${id}/photo`); }
  menuPhoto(rid: number, id: number) {
    return firstValueFrom(this.http.get(`${API_BASE}/api/restaurants/${rid}/menu/${id}/photo`, { responseType: 'blob' }));
  }

  overview(rid: number) { return this.get<Overview>(`/api/restaurants/${rid}/overview`); }
  orderAlerts(rid: number) { return this.get<OrderAlert[]>(`/api/restaurants/${rid}/order-alerts`); }
  orders(rid: number, status?: string, days?: number) { return this.get<Order[]>(`/api/restaurants/${rid}/orders`, { status, days }); }
  setOrderStatus(rid: number, id: number, status: OrderStatus, notifyCustomer: boolean) {
    return this.put<{ order: Order; notifyError: string | null }>(`/api/restaurants/${rid}/orders/${id}/status`, { status, notifyCustomer });
  }
  bookings(rid: number, upcoming: boolean) { return this.get<Booking[]>(`/api/restaurants/${rid}/bookings`, { upcoming }); }
  setBookingStatus(rid: number, id: number, status: BookingStatus, notifyCustomer: boolean) {
    return this.put<{ booking: Booking; notifyError: string | null }>(`/api/restaurants/${rid}/bookings/${id}/status`, { status, notifyCustomer });
  }
  customers(rid: number, search?: string) { return this.get<Customer[]>(`/api/restaurants/${rid}/customers`, { search }); }
  pauseBot(rid: number, cid: number, hours?: number) { return this.post<{ botPausedUntil: string }>(`/api/restaurants/${rid}/customers/${cid}/pause`, { hours }); }
  resumeBot(rid: number, cid: number) { return this.post<void>(`/api/restaurants/${rid}/customers/${cid}/resume`); }
  conversations(rid: number) { return this.get<Conversation[]>(`/api/restaurants/${rid}/conversations`); }
  messages(rid: number, cid: number) { return this.get<ChatMessage[]>(`/api/restaurants/${rid}/customers/${cid}/messages`); }
  sendStaffMessage(rid: number, cid: number, text: string, pauseBot: boolean) {
    return this.post<{ botPausedUntil: string | null }>(`/api/restaurants/${rid}/customers/${cid}/messages`, { text, pauseBot });
  }
  simulate(rid: number, phone: string, name: string, text: string, replyId?: string) {
    return this.post<SimulatorResult>(`/api/restaurants/${rid}/simulator`, { phone, name, text, replyId });
  }
  feedback(rid: number, days: number) { return this.get<FeedbackReport>(`/api/restaurants/${rid}/feedback`, { days }); }
}

// ---------- Currently selected restaurant ----------

const RKEY = 'chatserve.restaurant';

@Injectable({ providedIn: 'root' })
export class CurrentRestaurant {
  private api = inject(Api);
  readonly list = signal<RestaurantSummary[]>([]);
  readonly id = signal<number | null>(null);

  async load() {
    const list = await this.api.restaurants();
    this.list.set(list);
    let saved: number | null = null;
    try { saved = Number(localStorage.getItem(RKEY)) || null; } catch { /* ignore */ }
    const current = this.id() ?? saved;
    this.id.set(list.find(r => r.id === current)?.id ?? list[0]?.id ?? null);
  }

  select(id: number) {
    this.id.set(id);
    try { localStorage.setItem(RKEY, String(id)); } catch { /* ignore */ }
  }

  get current() { return this.list().find(r => r.id === this.id()) ?? null; }

  /** Words for the selected business (Menu vs Products vs Services). */
  get terms() { return termsFor(this.current?.businessType); }

  /** Restaurants grouped by client, for the switcher. */
  groups() {
    const map = new Map<string, RestaurantSummary[]>();
    for (const r of this.list()) map.set(r.organizationName, [...(map.get(r.organizationName) ?? []), r]);
    return [...map.entries()].map(([name, items]) => ({ name, items }));
  }
}

/** A random, easy-to-type password (no look-alike characters). */
export function randomPassword() {
  const chars = 'abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789';
  const bytes = crypto.getRandomValues(new Uint8Array(12));
  return Array.from(bytes, b => chars[b % chars.length]).join('');
}

// ---------- Helpers ----------

export function money(v: number | null | undefined, currency = 'Rs') {
  return `${currency} ${Math.round(v ?? 0).toLocaleString('en-PK')}`;
}

export function when(iso: string | null | undefined) {
  if (!iso) return '';
  const d = new Date(iso);
  const today = new Date();
  const time = d.toLocaleTimeString('en-PK', { hour: 'numeric', minute: '2-digit' });
  if (d.toDateString() === today.toDateString()) return time;
  return d.toLocaleDateString('en-PK', { day: 'numeric', month: 'short' }) + ', ' + time;
}

export function downloadCsv(filename: string, rows: (string | number | null | undefined)[][]) {
  const csv = rows.map(r => r.map(c => {
    const s = c === null || c === undefined ? '' : String(c);
    return /[",\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
  }).join(',')).join('\r\n');
  // BOM so Excel shows non-Latin text and emoji correctly
  const blob = new Blob(['﻿' + csv], { type: 'text/csv;charset=utf-8' });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = filename;
  a.click();
  URL.revokeObjectURL(a.href);
}
