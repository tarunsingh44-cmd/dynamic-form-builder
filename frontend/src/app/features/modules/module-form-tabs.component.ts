import { Component, inject, input } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { Router } from '@angular/router';
import { FormNavigation, ModuleNavigation } from '../../core/models/configuration.models';
import {
  ConfirmDialogComponent,
  ConfirmDialogData,
} from '../../shared/confirm-dialog.component';

/**
 * Phase 11 — a module's published forms as a strip of tabs above the form, so a
 * person moves between them like the pages of one report (the legacy Safety
 * Monthly Report: Man Power, Accident / Incident, Plant Safety Inspection ...).
 *
 * Shown only for a module whose "Show forms as tabs" setting is on. The tabs are
 * the module's published, active forms in their configured order — straight from
 * the navigation the sidebar already loaded, so this costs no extra request and
 * names no module or form anywhere in code.
 *
 * Every tab is still its own form with its own submissions. Switching tabs opens
 * the other form; if the current one has changes that are not saved, the person
 * is asked first rather than losing them silently.
 */
@Component({
  selector: 'app-module-form-tabs',
  imports: [MatIconModule],
  template: `
    <header class="mft__head">
      <mat-icon class="mft__icon">{{ module().icon || 'folder' }}</mat-icon>
      <h1 class="mft__title">{{ module().name }}</h1>
    </header>

    <nav class="mft__tabs" [attr.aria-label]="'Forms in ' + module().name" data-block="form-tabs">
      @for (form of module().forms; track form.id) {
        <a
          class="mft__tab"
          [class.mft__tab--active]="isActive(form)"
          [attr.aria-current]="isActive(form) ? 'page' : null"
          [attr.title]="form.description || form.name"
          [href]="hrefFor(form)"
          (click)="open($event, form)"
          [attr.data-form-tab]="form.code"
        >
          {{ form.name }}
        </a>
      }
    </nav>
  `,
  styles: [
    `
      :host {
        display: block;
        margin-bottom: 16px;
      }

      .mft__head {
        display: flex;
        align-items: center;
        gap: 10px;
        margin-bottom: 12px;
      }

      .mft__icon {
        color: var(--fe-brand);
      }

      .mft__title {
        margin: 0;
        font-size: clamp(1.2rem, 2vw, 1.5rem);
        font-weight: 600;
        color: var(--fe-text-strong);
      }

      /* Wraps onto a second line like the legacy report, instead of hiding tabs
         behind scroll arrows: every page of the report stays one click away. */
      .mft__tabs {
        display: flex;
        flex-wrap: wrap;
        gap: 6px;
        padding: 6px;
        border: 1px solid var(--fe-border);
        border-radius: 12px;
        background: var(--fe-surface);
      }

      .mft__tab {
        padding: 7px 14px;
        border-radius: 8px;
        font-size: 13px;
        font-weight: 500;
        line-height: 1.3;
        color: var(--fe-text);
        text-decoration: none;
        white-space: nowrap;
        transition: background-color 120ms ease, color 120ms ease;
      }

      .mft__tab:hover {
        background: var(--fe-brand-soft);
        color: var(--fe-brand-strong);
      }

      .mft__tab:focus-visible {
        outline: 2px solid var(--fe-brand);
        outline-offset: 1px;
      }

      .mft__tab--active,
      .mft__tab--active:hover {
        background: var(--fe-brand);
        color: #ffffff;
      }
    `,
  ],
})
export class ModuleFormTabsComponent {
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);

  /** The module, with its published forms in display order. */
  readonly module = input.required<ModuleNavigation>();

  /** The form open below the tabs, by code (any case). */
  readonly activeFormCode = input<string>('');

  /** True while the open form has changes that are not saved. */
  readonly dirty = input(false);

  protected isActive(form: FormNavigation): boolean {
    return form.code.toLowerCase() === this.activeFormCode().toLowerCase();
  }

  /** A real link, so "open in new tab" works as people expect. */
  protected hrefFor(form: FormNavigation): string {
    return this.router.serializeUrl(this.router.createUrlTree(this.commandsFor(form)));
  }

  protected open(event: MouseEvent, form: FormNavigation): void {
    // Ctrl/Cmd/Shift-click or a middle click: let the browser open it elsewhere.
    if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey) {
      return;
    }

    event.preventDefault();

    if (this.isActive(form)) {
      return;
    }

    if (!this.dirty()) {
      void this.router.navigate(this.commandsFor(form));
      return;
    }

    const data: ConfirmDialogData = {
      title: 'Leave this form?',
      message: `You have changes that are not saved. Switch to "${form.name}" without saving them? Use Save draft first to keep them.`,
      confirmLabel: 'Switch without saving',
      destructive: true,
    };

    this.dialog
      .open(ConfirmDialogComponent, { data })
      .afterClosed()
      .subscribe((confirmed) => {
        if (confirmed) {
          void this.router.navigate(this.commandsFor(form));
        }
      });
  }

  private commandsFor(form: FormNavigation): string[] {
    return ['/modules', this.module().routeSegment, 'forms', form.code.toLowerCase()];
  }
}
