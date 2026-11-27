import { inject } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { CanActivateFn, Router } from '@angular/router';
import { filter, map, take } from 'rxjs';
import { PropertyRole } from './models';
import { SessionService } from './session.service';

const whenReady = () => {
  const session = inject(SessionService);
  return toObservable(session.ready).pipe(filter(Boolean), take(1), map(() => session));
};

export const authGuard: CanActivateFn = (_, state) => {
  const router = inject(Router);
  return whenReady().pipe(map(s => s.signedIn() ? true : router.createUrlTree(['/giris'], { queryParams: { r: state.url } })));
};

/** A signed-in user without a completed profile (name, KVKK) finishes it first. */
export const profileGuard: CanActivateFn = () => {
  const router = inject(Router);
  return whenReady().pipe(map(s => s.profile()?.isProfileCompleted !== false ? true : router.createUrlTree(['/panel/profil-tamamla'])));
};

/** Pages of a site need one; a user without any is sent to start (set up or join). */
export const siteGuard: CanActivateFn = () => {
  const router = inject(Router);
  return whenReady().pipe(map(s => s.property() ? true : router.createUrlTree(['/panel/baslangic'])));
};

/** route data: { roles: PropertyRole[] } */
export const roleGuard: CanActivateFn = route => {
  const router = inject(Router);
  const roles = (route.data['roles'] ?? []) as PropertyRole[];
  return whenReady().pipe(map(s => roles.length === 0 || s.has(...roles) ? true : router.createUrlTree(['/panel'])));
};

export const guestGuard: CanActivateFn = () => {
  const router = inject(Router);
  return whenReady().pipe(map(s => s.signedIn() ? router.createUrlTree(['/panel']) : true));
};
