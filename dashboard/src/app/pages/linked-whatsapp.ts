import { Component, DestroyRef, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, CurrentRestaurant, LinkedWhatsAppGroup, LinkedWhatsAppStatus } from '../core/api';
import { Auth } from '../core/auth';
import { errorText, Toasts } from '../core/toast';

const statusText: Record<string, string> = {
  'not-linked': 'Not connected', connecting: 'Starting connection', qr: 'Scan the QR',
  connected: 'Phone connected', disconnected: 'Disconnected', unavailable: 'Connector unavailable',
  'duplicate-number': 'Number already connected',
};

@Component({
  selector: 'app-linked-whatsapp',
  imports: [FormsModule, RouterLink],
  template: `
    <section class="workspace-intro">
      <div>
        <h1>Connect WhatsApp</h1>
        <p>Connect {{ restaurants.current?.name ?? 'your restaurant' }} so customers can order by messaging your number.</p>
      </div>
    </section>

    @if (state(); as setup) {
      @if (!setup.configured) {
        <div class="card"><h2>Connector setup required</h2><p class="muted">Your ChatServe administrator needs to start the WhatsApp Web connector before you can pair a phone.</p></div>
      } @else {
        <div class="grid-2">
          <section class="card form-col">
            <div class="card-head"><h2>1. Link the restaurant phone</h2><span class="pill" [class.ok]="setup.state === 'connected'">{{ labels[setup.state] ?? setup.state }}</span></div>
            @if (setup.state === 'connected') {
              @if (setup.phone) { <p class="linked-note">Linked number <b>+{{ setup.phone }}</b></p> }
              @if (setup.active) {
                <p class="muted linked-note">WhatsApp replies enabled. Customers can message this number.</p>
              } @else {
                <p class="muted linked-note">Enable replies to start the bot on this number. You can set up the kitchen group later.</p>
                <div class="row"><button type="button" class="btn primary" [disabled]="busy()" (click)="enableReplies()">Enable WhatsApp replies</button></div>
              }
            } @else if (setup.state === 'duplicate-number') {
              <p class="alert" role="status">This WhatsApp number is already connected to another branch. Disconnect this device and link this branch’s own number.</p>
            } @else {
              <p class="muted linked-note">On the restaurant phone, open <b>WhatsApp → Linked devices → Link a device</b>. Scan the code below when it appears.</p>
              @if (setup.qr) {
                <img class="linked-qr" [src]="setup.qr" width="240" height="240" alt="Scan this QR with the restaurant's WhatsApp Linked devices screen" />
              } @else {
                <div class="row"><button type="button" class="btn primary" [disabled]="busy() || setup.state === 'connecting'" (click)="pair()">{{ setup.linkedWhatsAppRequested ? 'Reconnect' : 'Show QR code' }}</button></div>
              }
              @if (setup.active) { <p class="alert" role="status">Staff can answer on the phone while the bot is offline.</p> }
            }
            @if (setup.linkedWhatsAppRequested) {
              <div class="row"><button type="button" class="btn danger-ghost sm" [disabled]="busy()" (click)="disconnect()">Disconnect linked device</button></div>
            }
          </section>

          <section class="card form-col">
            <div class="card-head"><h2>2. Choose the kitchen group</h2>@if (setup.groupId) { <span class="pill ok">Alerts enabled</span> }</div>
            <p class="muted linked-note">Choose an existing staff group this number can post in. Confirmed orders send a ticket to that group.</p>
            @if (setup.state === 'connected') {
              <label class="field"><span>Kitchen WhatsApp group</span>
                <select [ngModel]="selection()" (ngModelChange)="selection.set($event)" [disabled]="loadingGroups()">
                  <option value="">No kitchen group</option>
                  @for (group of groups(); track group.id) { <option [value]="group.id">{{ group.name }}</option> }
                </select>
              </label>
              <div class="row">
                <button type="button" class="btn primary" [disabled]="selection() === (setup.groupId ?? '') || busy() || loadingGroups()" (click)="saveGroup()">{{ setup.active ? 'Save group' : 'Enable bot and group alerts' }}</button>
                <button type="button" class="btn ghost" [disabled]="loadingGroups()" (click)="loadGroups()">Refresh groups</button>
              </div>
              @if (!groups().length && !loadingGroups()) { <small class="muted">If the kitchen group is missing, add the restaurant number to it and refresh.</small> }
            } @else { <p class="muted linked-note">Link the phone first to see its groups.</p> }
          </section>
        </div>

        <form class="card form-col" (ngSubmit)="saveStaffNumbers()">
          <h2>3. Send alerts to staff numbers</h2>
          <p class="muted linked-note">Staff can receive confirmed orders directly on WhatsApp and manage orders by replying. Use staff numbers with or without a kitchen group.</p>
          <label class="field"><span>Staff WhatsApp numbers</span>
            <input name="staffNumbers" [ngModel]="staffInput()" (ngModelChange)="staffInput.set($event)" placeholder="+92 300 1234567, +92 333 1234567" [disabled]="busy()" />
          </label>
          <small class="muted">Include the country code and separate numbers with commas. Clear the field and save to remove all staff numbers.</small>
          <div class="row"><button type="submit" class="btn primary" [disabled]="busy() || staffInput() === (setup.staffNumbers ?? '')">Save staff numbers</button></div>
        </form>

        <section class="card form-col">
          <div class="card-head"><h2>4. Try an order</h2><span class="pill" [class.ok]="setup.voiceConfigured">Voice notes {{ setup.voiceConfigured ? 'configured' : 'not configured' }}</span></div>
          <p class="muted linked-note">From another phone, send the restaurant a menu question, place an order and confirm it. Check the Orders page and your configured WhatsApp alert recipients.</p>
          @if (!setup.voiceConfigured) {
            <p class="muted linked-note">Add an OpenAI API key under <b>Settings → Voice notes</b> to transcribe voice notes. The bot uses the same OpenAI key to answer the transcribed text.</p>
          }
          <div class="row">
            <a class="btn ghost" routerLink="/orders">Open orders</a>
            @if (auth.isAdmin()) { <a class="btn ghost" routerLink="/settings">Voice settings</a> }
          </div>
        </section>
      }
    } @else { <p class="muted" role="status">{{ loadError() || 'Checking WhatsApp connection…' }}</p> }
    @if (state() && loadError()) { <p class="alert error" role="status">{{ loadError() }}</p> }
  `,
  styles: [`
    .linked-note { margin: 0; }
    .linked-qr { width: min(240px, 100%); height: auto; border: 1px solid var(--border); border-radius: 12px; }
  `],
})
export class LinkedWhatsAppPage {
  readonly restaurants = inject(CurrentRestaurant);
  readonly auth = inject(Auth);
  private api = inject(Api);
  private toasts = inject(Toasts);
  readonly labels = statusText;
  readonly state = signal<LinkedWhatsAppStatus | null>(null);
  readonly groups = signal<LinkedWhatsAppGroup[]>([]);
  readonly selection = signal('');
  readonly staffInput = signal('');
  readonly busy = signal(false);
  readonly loadError = signal('');
  readonly loadingGroups = signal(false);
  private version = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.version++; });
    effect(onCleanup => {
      const rid = this.restaurants.id();
      const version = ++this.version;
      this.state.set(null);
      this.groups.set([]);
      this.selection.set('');
      this.staffInput.set('');
      this.loadError.set('');
      this.busy.set(false);
      this.loadingGroups.set(false);
      if (!rid) {
        this.loadError.set('Select a restaurant first.');
        return;
      }

      let timer: ReturnType<typeof setTimeout> | undefined;
      let previous: LinkedWhatsAppStatus | null = null;
      const refresh = async () => {
        try {
          const setup = await this.api.linkedWhatsApp(rid);
          if (version !== this.version) return;
          this.state.set(setup);
          this.loadError.set('');
          if (!previous || previous.groupId !== setup.groupId) this.selection.set(setup.groupId ?? '');
          if (!previous || this.staffInput() === (previous.staffNumbers ?? '')) this.staffInput.set(setup.staffNumbers ?? '');
          if (setup.state === 'connected' && previous?.state !== 'connected') void this.loadGroups();
          previous = setup;
        } catch (error) {
          if (version === this.version) this.loadError.set(errorText(error));
        } finally {
          if (version === this.version) timer = setTimeout(refresh, previous?.state === 'connected' ? 6000 : 2000);
        }
      };
      void refresh();
      onCleanup(() => { clearTimeout(timer); });
    });
  }

  async loadGroups() {
    const rid = this.restaurants.id();
    if (!rid || this.loadingGroups()) return;
    const version = this.version;
    this.loadingGroups.set(true);
    try {
      const groups = await this.api.linkedWhatsAppGroups(rid);
      if (version === this.version) this.groups.set(groups);
    } catch (error) {
      if (version === this.version) this.toasts.error(errorText(error));
    } finally {
      if (version === this.version) this.loadingGroups.set(false);
    }
  }

  pair() { return this.perform(async rid => { await this.api.pairLinkedWhatsApp(rid); }); }

  enableReplies() {
    return this.perform(async rid => {
      await this.api.enableLinkedWhatsApp(rid);
      this.toasts.ok('WhatsApp replies are enabled.');
    });
  }

  saveGroup() {
    const group = this.selection() || null;
    return this.perform(async rid => {
      await this.api.saveLinkedWhatsAppGroup(rid, group);
      this.toasts.ok(group ? 'Kitchen group saved. WhatsApp Web replies are enabled.' : 'Kitchen group alerts turned off.');
    });
  }

  saveStaffNumbers() {
    const numbers = this.staffInput();
    const version = this.version;
    return this.perform(async rid => {
      const saved = await this.api.saveLinkedWhatsAppStaffNumbers(rid, numbers);
      if (version !== this.version) return;
      this.staffInput.set(saved.staffNumbers ?? '');
      this.state.update(setup => setup && { ...setup, staffNumbers: saved.staffNumbers });
      this.toasts.ok('Staff numbers saved.');
    });
  }

  disconnect() {
    return this.perform(async rid => {
      const response = await this.api.disconnectLinkedWhatsApp(rid);
      this.toasts.ok(response.message);
    });
  }

  private async perform(action: (rid: number) => Promise<void>) {
    const rid = this.restaurants.id();
    if (!rid || this.busy()) return;
    const version = this.version;
    this.busy.set(true);
    try { await action(rid); }
    catch (error) { if (version === this.version) this.toasts.error(errorText(error)); }
    finally { if (version === this.version) this.busy.set(false); }
  }
}
