import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { SetupApi } from './setup.service';

/**
 * Phase 12B — on a new installation with no database yet, every screen leads to the
 * Setup page. Once the API has a database this costs one cached request.
 */
export const setupDoneGuard: CanActivateFn = async () => {
  const router = inject(Router);
  const setup = inject(SetupApi);

  return (await setup.isRequired()) ? router.createUrlTree(['/setup']) : true;
};

/** The Setup page itself only opens while setup is needed (the API enforces this too). */
export const setupRequiredGuard: CanActivateFn = async () => {
  const router = inject(Router);
  const setup = inject(SetupApi);

  return (await setup.isRequired()) ? true : router.createUrlTree(['/login']);
};
