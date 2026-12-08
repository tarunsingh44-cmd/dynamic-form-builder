import { Injectable, inject } from '@angular/core';
import { Observable, map, of, shareReplay, switchMap } from 'rxjs';
import { ApiClient } from '../http/api.client';
import { PersonOption, RoleOption } from '../models/admin.models';

/**
 * Phase 10 — the people a User field offers, and the roles the builder may limit
 * one to.
 *
 * Open to anybody who can open a form (GET /api/users/lookup), not only to user
 * administrators. The list per role is fetched once per session and shared by every
 * User field on every form; a person already chosen on a record who is no longer in
 * that list (they left, or changed role) is fetched on its own so the record still
 * shows their name.
 */
@Injectable({ providedIn: 'root' })
export class PeopleService {
  private readonly api = inject(ApiClient);
  private readonly lists = new Map<string, Observable<PersonOption[]>>();
  private roles$: Observable<RoleOption[]> | null = null;

  /** Active people, optionally only those holding the role, plus `include` if given. */
  options(roleId?: string | null, include?: string | null): Observable<PersonOption[]> {
    const key = roleId || '*';

    let list$ = this.lists.get(key);

    if (!list$) {
      list$ = this.api
        .get<PersonOption[]>('/users/lookup', { roleId: roleId || null })
        .pipe(shareReplay({ bufferSize: 1, refCount: false }));
      this.lists.set(key, list$);
    }

    return list$.pipe(
      switchMap((people) =>
        !include || people.some((person) => person.id === include)
          ? of(people)
          : this.api
              .get<PersonOption[]>('/users/lookup', { roleId: roleId || null, include })
              .pipe(
                map((withChosen) => {
                  const extra = withChosen.find((person) => person.id === include);
                  return extra ? [...people, extra] : people;
                }),
              ),
      ),
    );
  }

  roles(): Observable<RoleOption[]> {
    this.roles$ ??= this.api
      .get<RoleOption[]>('/users/lookup/roles')
      .pipe(shareReplay({ bufferSize: 1, refCount: false }));

    return this.roles$;
  }
}
