/** Mirrors Domain/Enums/FormStatus.cs. Serialised as a camelCase string. */
export type FormStatus = 'draft' | 'published';

export interface Module {
  id: string;
  code: string;
  name: string;
  description?: string | null;
  icon?: string | null;
  displayOrder: number;
  isActive: boolean;
  /** Phase 11 — draw this module's forms as tabs above the form. */
  showFormsAsTabs: boolean;
  /** Derived server-side from the code — Angular never builds a route itself. */
  routeSegment: string;
  formCount: number;
  publishedFormCount: number;
  createdAtUtc: string;
  modifiedAtUtc?: string | null;
}

export interface CreateModuleRequest {
  code: string;
  name: string;
  description?: string | null;
  icon?: string | null;
  displayOrder: number;
  isActive: boolean;
  showFormsAsTabs?: boolean;
}

export type UpdateModuleRequest = Omit<CreateModuleRequest, 'code'>;

export interface FormDefinition {
  id: string;
  moduleId: string;
  moduleCode: string;
  moduleName: string;
  code: string;
  name: string;
  description?: string | null;
  instructions?: string | null;
  status: FormStatus;
  isActive: boolean;
  displayOrder: number;
  publishedAtUtc?: string | null;

  /**
   * Computed by the server from the lifecycle rules. The toolbar reads these
   * instead of re-deriving them, so the UI and the API cannot disagree about
   * whether a form may be published.
   */
  canEditStructure: boolean;
  canPublish: boolean;
  canRevertToDraft: boolean;
  canAcceptSubmissions: boolean;

  createdAtUtc: string;
  modifiedAtUtc?: string | null;
}

export interface CreateFormRequest {
  moduleId: string;
  code: string;
  name: string;
  description?: string | null;
  instructions?: string | null;
  displayOrder: number;
}

export interface UpdateFormRequest {
  moduleId: string;
  name: string;
  description?: string | null;
  instructions?: string | null;
  displayOrder: number;
  isActive: boolean;
}

export interface Master {
  id: string;
  code: string;
  name: string;
  description?: string | null;
  isActive: boolean;
  itemCount: number;
  activeItemCount: number;

  /** Phase 10 — the list this one hangs off (Area, for Sub-area). */
  parentMasterId?: string | null;
  parentMasterCode?: string | null;
  parentMasterName?: string | null;

  createdAtUtc: string;
  modifiedAtUtc?: string | null;
}

export interface MasterItem {
  id: string;
  masterId: string;
  code: string;
  label: string;
  displayOrder: number;
  isActive: boolean;

  /** Phase 10 — the parent-list value this belongs to. */
  parentItemId?: string | null;
  parentCode?: string | null;
  parentLabel?: string | null;
}

/** What a dropdown consumes from Phase 3 onwards. */
export interface LookupOption {
  value: string;
  label: string;
}

export interface ModuleNavigation {
  id: string;
  code: string;
  name: string;
  icon?: string | null;
  routeSegment: string;
  displayOrder: number;
  /** Phase 11 — the form page draws `forms` as tabs. */
  showFormsAsTabs?: boolean;
  forms: FormNavigation[];
}

export interface FormNavigation {
  id: string;
  code: string;
  name: string;
  description?: string | null;
  displayOrder: number;
}
