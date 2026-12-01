import { Component, DestroyRef, effect, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, CurrentRestaurant, ORDER_TYPE_LABEL, OrderAlert, when } from './api';
import { Toasts } from './toast';

@Component({
  selector: 'app-order-alerts',
  imports: [RouterLink],
  template: `
    <div class="order-alerts" (keydown.escape)="open.set(false); bell.focus()">
      <button #bell class="btn alert-bell" type="button" (click)="open.set(!open())"
        [attr.aria-expanded]="open()" aria-controls="order-alert-panel"
        [attr.aria-label]="unread() ? 'Order alerts, ' + unread() + ' new' : 'Order alerts'">
        <svg width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" aria-hidden="true">
          <path stroke-linecap="round" stroke-linejoin="round" d="M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9M10 21h4" />
        </svg>
        @if (unread()) { <span class="alert-count" aria-hidden="true">{{ unread() > 99 ? '99+' : unread() }}</span> }
      </button>
      @if (open()) {
        <section id="order-alert-panel" class="card alert-panel" aria-label="Order alerts">
          <div class="card-head"><h2>Order alerts</h2><button class="btn sm" type="button" (click)="toggleSound()">{{ sound() ? 'Mute sound' : 'Enable sound' }}</button></div>
          <p class="muted small">New confirmed orders for this restaurant.</p>
          @if (disconnected()) { <p class="warn-text small" role="status">Connection interrupted. Retrying…</p> }
          @if (alerts().length) {
            <ul class="alert-orders">
              @for (order of alerts(); track order.id) {
                <li><div><strong>#{{ order.id }} · {{ order.customerName }}</strong><div class="muted small">{{ types[order.type] }}</div></div><time class="small muted" [attr.datetime]="order.confirmedAt">{{ when(order.confirmedAt) }}</time></li>
              }
            </ul>
          } @else { <p class="muted">{{ ready() ? 'No confirmed orders in the last hour.' : 'Checking for orders…' }}</p> }
          <div class="row alert-footer">
            <a class="btn primary sm" routerLink="/orders" (click)="unread.set(0); open.set(false)">View orders</a>
            @if (unread()) { <button class="link small" type="button" (click)="unread.set(0)">Mark as read</button> }
          </div>
        </section>
      }
    </div>
  `,
})
export class OrderAlerts {
  private api = inject(Api);
  private restaurants = inject(CurrentRestaurant);
  private toasts = inject(Toasts);
  private audio?: AudioContext;
  readonly open = signal(false);
  readonly sound = signal(false);
  readonly unread = signal(0);
  readonly ready = signal(false);
  readonly disconnected = signal(false);
  readonly alerts = signal<OrderAlert[]>([]);
  readonly types = ORDER_TYPE_LABEL;
  readonly when = when;

  constructor() {
    inject(DestroyRef).onDestroy(() => { void this.audio?.close().catch(() => undefined); });
    effect(onCleanup => {
      const restaurantId = this.restaurants.id();
      this.alerts.set([]);
      this.unread.set(0);
      this.ready.set(false);
      this.disconnected.set(false);
      this.open.set(false);
      if (!restaurantId) return;

      let previousIds: Set<number> | undefined;
      let timer: ReturnType<typeof setTimeout> | undefined;
      let stopped = false;
      const poll = async () => {
        try {
          const latest = await this.api.orderAlerts(restaurantId);
          if (stopped || this.restaurants.id() !== restaurantId) return;
          const newOrders = previousIds ? latest.filter(order => !previousIds!.has(order.id)) : [];
          previousIds = new Set(latest.map(order => order.id));
          this.alerts.set(latest.slice(0, 8));
          this.ready.set(true);
          this.disconnected.set(false);
          if (newOrders.length) {
            this.unread.update(count => count + newOrders.length);
            if (this.sound()) this.chime();
          }
        } catch {
          if (!stopped && this.restaurants.id() === restaurantId) this.disconnected.set(true);
        } finally {
          if (!stopped) timer = setTimeout(poll, 8000);
        }
      };
      void poll();
      onCleanup(() => { stopped = true; clearTimeout(timer); });
    });
  }

  async toggleSound() {
    if (this.sound()) { this.sound.set(false); return; }
    try {
      this.audio ??= new AudioContext();
      await this.audio.resume();
      this.sound.set(true);
      this.chime();
    } catch {
      this.sound.set(false);
      this.toasts.error('Sound could not be enabled in this browser. Visual order alerts are still available.');
    }
  }

  private chime() {
    if (!this.audio || this.audio.state !== 'running') return;
    const audio = this.audio;
    [740, 990].forEach((frequency, index) => {
      const tone = audio.createOscillator();
      const volume = audio.createGain();
      const start = audio.currentTime + index * 0.16;
      tone.type = 'sine';
      tone.frequency.value = frequency;
      volume.gain.setValueAtTime(0.001, start);
      volume.gain.exponentialRampToValueAtTime(0.18, start + 0.025);
      volume.gain.exponentialRampToValueAtTime(0.001, start + 0.42);
      tone.connect(volume).connect(audio.destination);
      tone.start(start);
      tone.stop(start + 0.43);
      tone.onended = () => { tone.disconnect(); volume.disconnect(); };
    });
  }
}
