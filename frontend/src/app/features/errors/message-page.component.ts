import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { ActivatedRoute, RouterLink } from '@angular/router';

/**
 * One component for 403 / 404 and any future static message page. The text comes
 * from route data, so adding another one is a route entry, not a new component.
 */
@Component({
  selector: 'app-message-page',
  imports: [MatIconModule, MatButtonModule, RouterLink],
  template: `
    <div class="msg">
      <mat-icon class="msg__icon">{{ icon }}</mat-icon>
      <h1 class="msg__title">{{ title }}</h1>
      <p class="msg__body">{{ body }}</p>
      <a mat-flat-button color="primary" routerLink="/">Back to dashboard</a>
    </div>
  `,
  styles: [
    `
      .msg {
        display: grid;
        place-items: center;
        gap: 8px;
        text-align: center;
        padding: 48px 16px;
      }

      .msg__icon {
        font-size: 56px;
        width: 56px;
        height: 56px;
        opacity: 0.55;
      }

      .msg__title {
        margin: 0;
        font-size: 1.5rem;
        font-weight: 600;
      }

      .msg__body {
        margin: 0 0 12px;
        max-width: 46ch;
        opacity: 0.75;
      }
    `,
  ],
})
export class MessagePageComponent {
  private readonly data = inject(ActivatedRoute).snapshot.data;

  protected readonly icon = (this.data['icon'] as string) ?? 'info';
  protected readonly title = (this.data['title'] as string) ?? 'Something is missing';
  protected readonly body = (this.data['body'] as string) ?? '';
}
