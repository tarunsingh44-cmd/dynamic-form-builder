import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { FormDefinition, Module } from '../../core/models/configuration.models';
import {
  FormDefinitionService,
  ModuleService,
} from '../../core/services/configuration.services';

/**
 * What an end user sees when they pick a module from the sidebar: the forms in it
 * that are published and active.
 *
 * One component for every module. The route carries the module's code, and
 * everything on the page — title, description, the list of forms — comes from the
 * database. In Phase 3 each card's button opens the dynamic renderer instead of
 * explaining that it is not built yet.
 */
@Component({
  selector: 'app-module-home',
  imports: [
    RouterLink,
    MatCardModule,
    MatIconModule,
    MatButtonModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './module-home.component.html',
  styleUrl: './module-home.component.scss',
})
export class ModuleHomeComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly modules = inject(ModuleService);
  private readonly forms = inject(FormDefinitionService);

  protected readonly module = signal<Module | null>(null);
  protected readonly forms$ = signal<FormDefinition[]>([]);
  protected readonly loading = signal(true);
  protected readonly notFound = signal(false);

  constructor() {
    // The route segment is the module code in lower case with hyphens; the server
    // normalises it back, so it can be passed through unchanged.
    this.route.paramMap.subscribe((params) => {
      const segment = params.get('moduleCode');

      if (!segment) {
        this.notFound.set(true);
        this.loading.set(false);
        return;
      }

      this.load(segment);
    });
  }

  private load(segment: string): void {
    this.loading.set(true);
    this.notFound.set(false);

    this.modules.getByCode(segment).subscribe({
      next: (module) => {
        this.module.set(module);
        this.loadForms(module.id);
      },
      error: () => {
        this.module.set(null);
        this.forms$.set([]);
        this.notFound.set(true);
        this.loading.set(false);
      },
    });
  }

  private loadForms(moduleId: string): void {
    this.forms
      .list({ page: 1, pageSize: 100, moduleId, status: 'Published', isActive: true })
      .subscribe({
        next: (result) => {
          const items = result.items ?? [];
          const module = this.module();

          // Phase 11 — a module shown as tabs opens straight on its first form;
          // the tabs above it are the list of forms.
          if (module?.showFormsAsTabs && items.length > 0) {
            void this.router.navigate(
              ['/modules', module.routeSegment, 'forms', items[0].code.toLowerCase()],
              { replaceUrl: true },
            );
            return;
          }

          this.forms$.set(items);
          this.loading.set(false);
        },
        error: () => {
          this.forms$.set([]);
          this.loading.set(false);
        },
      });
  }
}
