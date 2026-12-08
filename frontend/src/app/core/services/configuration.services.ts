import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { ApiClient } from '../http/api.client';
import {
  CreateFormRequest,
  CreateModuleRequest,
  FormDefinition,
  LookupOption,
  Master,
  MasterItem,
  Module,
  ModuleNavigation,
  UpdateFormRequest,
  UpdateModuleRequest,
} from '../models/configuration.models';
import { PagedRequest, PagedResult } from '../models/api.models';
import {
  FormDefinitionContract,
  SaveFormStructureRequest,
} from '../models/form-structure.models';

/**
 * Modules. Thin by design — the CRUD component drives list/create/update through
 * ApiClient using the endpoint in its config, so these methods exist for the calls
 * that are not generic CRUD.
 */
@Injectable({ providedIn: 'root' })
export class ModuleService {
  private readonly api = inject(ApiClient);

  /**
   * Cached because the navigation call runs on every shell load and the form editor
   * needs the same list for its module picker.
   */
  private readonly navigationState = signal<ModuleNavigation[]>([]);
  readonly navigation = this.navigationState.asReadonly();

  list(request: PagedRequest & { isActive?: boolean }): Observable<PagedResult<Module>> {
    return this.api.getPaged<Module>('/modules', request);
  }

  get(id: string): Observable<Module> {
    return this.api.get<Module>(`/modules/${id}`);
  }

  getByCode(code: string): Observable<Module> {
    return this.api.get<Module>(`/modules/by-code/${encodeURIComponent(code)}`);
  }

  create(request: CreateModuleRequest): Observable<Module> {
    return this.api.post<Module>('/modules', request);
  }

  update(id: string, request: UpdateModuleRequest): Observable<Module> {
    return this.api.put<Module>(`/modules/${id}`, request);
  }

  setActive(id: string, isActive: boolean): Observable<unknown> {
    return this.api.patch(`/modules/${id}/active`, { isActive });
  }

  remove(id: string): Observable<unknown> {
    return this.api.delete(`/modules/${id}`);
  }

  reorder(orderedIds: string[]): Observable<unknown> {
    return this.api.post('/modules/reorder', { orderedIds });
  }

  /** Active modules and their published forms — what the sidebar renders. */
  loadNavigation(): Observable<ModuleNavigation[]> {
    return this.api
      .get<ModuleNavigation[]>('/modules/navigation')
      .pipe(tap((modules) => this.navigationState.set(modules)));
  }

  /** Called after any change that could affect what the sidebar shows. */
  refreshNavigation(): void {
    this.loadNavigation().subscribe({ error: () => undefined });
  }
}

@Injectable({ providedIn: 'root' })
export class FormDefinitionService {
  private readonly api = inject(ApiClient);

  list(
    request: PagedRequest & { moduleId?: string; status?: string; isActive?: boolean },
  ): Observable<PagedResult<FormDefinition>> {
    return this.api.getPaged<FormDefinition>('/forms', request);
  }

  get(id: string): Observable<FormDefinition> {
    return this.api.get<FormDefinition>(`/forms/${id}`);
  }

  create(request: CreateFormRequest): Observable<FormDefinition> {
    return this.api.post<FormDefinition>('/forms', request);
  }

  update(id: string, request: UpdateFormRequest): Observable<FormDefinition> {
    return this.api.put<FormDefinition>(`/forms/${id}`, request);
  }

  publish(id: string): Observable<FormDefinition> {
    return this.api.post<FormDefinition>(`/forms/${id}/publish`);
  }

  revertToDraft(id: string): Observable<FormDefinition> {
    return this.api.post<FormDefinition>(`/forms/${id}/revert-to-draft`);
  }

  setActive(id: string, isActive: boolean): Observable<unknown> {
    return this.api.patch(`/forms/${id}/active`, { isActive });
  }

  remove(id: string): Observable<unknown> {
    return this.api.delete(`/forms/${id}`);
  }

  // Phase 3 — the definition contract.

  /** The whole form, with dropdown choices already resolved. */
  getDefinition(id: string): Observable<FormDefinitionContract> {
    return this.api.get<FormDefinitionContract>(`/forms/${id}/definition`);
  }

  /** By code, for a deep link that survives a configuration re-import. */
  getDefinitionByCode(moduleCode: string, formCode: string): Observable<FormDefinitionContract> {
    return this.api.get<FormDefinitionContract>(
      `/forms/by-code/${encodeURIComponent(moduleCode)}/${encodeURIComponent(formCode)}/definition`,
    );
  }

  /** Replaces the whole structure — what the Phase 4 builder will call on Save. */
  saveDefinition(
    id: string,
    request: SaveFormStructureRequest,
  ): Observable<FormDefinitionContract> {
    return this.api.put<FormDefinitionContract>(`/forms/${id}/definition`, request);
  }
}

@Injectable({ providedIn: 'root' })
export class MasterDataService {
  private readonly api = inject(ApiClient);

  list(request: PagedRequest & { isActive?: boolean }): Observable<PagedResult<Master>> {
    return this.api.getPaged<Master>('/masters', request);
  }

  get(id: string): Observable<Master> {
    return this.api.get<Master>(`/masters/${id}`);
  }

  listItems(masterId: string, request: PagedRequest): Observable<PagedResult<MasterItem>> {
    return this.api.getPaged<MasterItem>(`/masters/${masterId}/items`, request);
  }

  setItemActive(masterId: string, itemId: string, isActive: boolean): Observable<unknown> {
    return this.api.patch(`/masters/${masterId}/items/${itemId}/active`, { isActive });
  }

  setActive(id: string, isActive: boolean): Observable<unknown> {
    return this.api.patch(`/masters/${id}/active`, { isActive });
  }

  /**
   * Options for one list, by code. From Phase 3 this is what a dropdown field calls,
   * which is why no option value is ever written into Angular source.
   */
  lookup(masterCode: string): Observable<LookupOption[]> {
    return this.api.get<LookupOption[]>(`/masters/lookup/${encodeURIComponent(masterCode)}`);
  }
}
