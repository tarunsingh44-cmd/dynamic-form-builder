import {
  Component,
  OnChanges,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { ErrorStateMatcher } from '@angular/material/core';
import {
  MatAutocompleteModule,
  MatAutocompleteSelectedEvent,
} from '@angular/material/autocomplete';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { Subscription } from 'rxjs';
import { PersonOption } from '../../core/models/admin.models';
import { PeopleService } from '../../core/services/people.service';
import { DynamicFieldBase } from '../dynamic-field.base';

/**
 * Phase 10 — a person: the responsible person, the area owner, the witness.
 *
 * The answer is the person's user id; what the person filling the form in sees and
 * types is a name. The list is every active user, or only those holding the role the
 * field names, and it comes from the server — this component has no idea which
 * roles exist.
 *
 * Typing filters the list; choosing sets the answer. Typing something that matches
 * nobody and leaving the box puts back the person already chosen, so the answer is
 * always either a real person or empty — never half a name.
 */
@Component({
  selector: 'app-dynamic-user',
  imports: [
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatAutocompleteModule,
    MatIconModule,
  ],
  template: `
    <mat-form-field appearance="outline" subscriptSizing="dynamic" class="dyn-field">
      <mat-label>{{ field.label }}</mat-label>
      <input
        matInput
        type="text"
        autocomplete="off"
        [formControl]="search"
        [matAutocomplete]="people"
        [errorStateMatcher]="errorState"
        [placeholder]="field.placeholder ?? 'Type a name'"
        [required]="field.isRequired"
        [readonly]="field.isReadOnly"
        [attr.data-field]="field.fieldName"
        (blur)="restore()"
      />
      <mat-icon matSuffix class="dyn-user__icon">person_search</mat-icon>
      <mat-autocomplete
        #people="matAutocomplete"
        [displayWith]="displayName"
        (optionSelected)="choose($event)"
      >
        @for (person of filtered(); track person.id) {
          <mat-option [value]="person" [attr.data-person]="person.userName">
            <span class="dyn-user__name">{{ person.fullName }}</span>
            @if (person.designation || person.department) {
              <span class="dyn-user__detail">{{ person.designation || person.department }}</span>
            }
          </mat-option>
        } @empty {
          <mat-option [value]="null" disabled>
            {{ loaded() ? 'Nobody matches' : 'Loading people…' }}
          </mat-option>
        }
      </mat-autocomplete>
      @if (field.helpText) {
        <mat-hint>{{ field.helpText }}</mat-hint>
      } @else if (field.userRoleName) {
        <mat-hint>People holding the role {{ field.userRoleName }}</mat-hint>
      }
      @if (errorMessage(); as message) {
        <mat-error>{{ message }}</mat-error>
      }
    </mat-form-field>
  `,
  styleUrl: './dynamic-field.shared.scss',
  styles: [
    `
      .dyn-user__icon {
        opacity: 0.6;
      }

      .dyn-user__name {
        display: block;
        line-height: 1.25;
      }

      .dyn-user__detail {
        display: block;
        font-size: 12px;
        line-height: 1.2;
        opacity: 0.65;
      }
    `,
  ],
})
export class DynamicUserComponent extends DynamicFieldBase implements OnInit, OnChanges, OnDestroy {
  private readonly peopleService = inject(PeopleService);

  /** What is typed in the box: a name while searching, a person once chosen. */
  protected readonly search = new FormControl<string | PersonOption | null>(null);

  protected readonly loaded = signal(false);
  private readonly people = signal<PersonOption[]>([]);
  private readonly typed = signal('');

  protected readonly filtered = computed(() => {
    const term = this.typed().trim().toLowerCase();
    const all = this.people().filter((person) => person.isActive);

    return term
      ? all
          .filter((person) =>
            `${person.fullName} ${person.userName} ${person.department ?? ''} ${person.designation ?? ''}`
              .toLowerCase()
              .includes(term),
          )
          .slice(0, 50)
      : all.slice(0, 50);
  });

  /** The box shows an error when the ANSWER is in error, not the text typed. */
  protected readonly errorState: ErrorStateMatcher = {
    isErrorState: () => this.hasError(),
  };

  private wired: FormControl | null = null;
  private readonly subscriptions = new Subscription();
  private answerChanges: Subscription | null = null;

  protected displayName = (value: string | PersonOption | null): string =>
    value && typeof value === 'object' ? value.fullName : (value ?? '');

  ngOnInit(): void {
    this.subscriptions.add(
      this.search.valueChanges.subscribe((value) => {
        this.typed.set(typeof value === 'string' ? value : '');
      }),
    );

    this.wire();
  }

  ngOnChanges(): void {
    this.wire();
  }

  ngOnDestroy(): void {
    this.subscriptions.unsubscribe();
    this.answerChanges?.unsubscribe();
  }

  protected choose(event: MatAutocompleteSelectedEvent): void {
    const person = event.option.value as PersonOption | null;

    if (!person) {
      return;
    }

    this.control.setValue(person.id);
    this.control.markAsDirty();
    this.control.markAsTouched();
    this.typed.set('');
  }

  /**
   * Leaving the box: an empty box clears the answer; anything else that is not a
   * chosen person goes back to showing whoever the answer is.
   */
  protected restore(): void {
    const text = this.search.value;

    if (typeof text === 'string') {
      if (text.trim() === '') {
        if (this.control.value) {
          this.control.setValue(null);
          this.control.markAsDirty();
        }
      } else {
        this.showAnswer();
      }
    }

    this.control.markAsTouched();
    this.typed.set('');
  }

  private wire(): void {
    const control = this.control;

    if (!control || control === this.wired) {
      return;
    }

    this.wired = control;
    this.answerChanges?.unsubscribe();

    this.syncDisabled();
    this.load(control.value);

    this.answerChanges = new Subscription();

    this.answerChanges.add(
      control.valueChanges.subscribe((value) => {
        // A value set from outside (a draft loading, a rule resetting it) may name
        // somebody not in the list yet — fetch them so the name shows.
        if (value && !this.people().some((person) => person.id === value)) {
          this.load(value);
        } else {
          this.showAnswer();
        }
      }),
    );

    this.answerChanges.add(control.statusChanges.subscribe(() => this.syncDisabled()));
  }

  private load(include: unknown): void {
    this.peopleService
      .options(this.field.userRoleId ?? null, typeof include === 'string' ? include : null)
      .subscribe({
        next: (people) => {
          this.people.set(people);
          this.loaded.set(true);
          this.showAnswer();
        },
        error: () => this.loaded.set(true),
      });
  }

  private showAnswer(): void {
    const id = this.control.value;
    const person = id ? this.people().find((candidate) => candidate.id === id) : null;

    this.search.setValue(person ?? (id ? String(id) : null), { emitEvent: false });
  }

  private syncDisabled(): void {
    if (this.control.disabled && this.search.enabled) {
      this.search.disable({ emitEvent: false });
    } else if (this.control.enabled && this.search.disabled) {
      this.search.enable({ emitEvent: false });
    }
  }
}
