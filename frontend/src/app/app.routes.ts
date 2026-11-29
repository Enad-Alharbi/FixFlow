import { Route, Routes } from '@angular/router';
import { provideTranslocoScope } from '@jsverse/transloco';
import { creatorGuard, planeGuard, roleGuard, signedOutGuard } from './core/auth/auth.guards';

// Feature strings live in public/i18n/system-status/ and load with this route (alias: systemStatus).
const systemStatus: Route = {
  path: '',
  title: 'titles.systemStatus',
  providers: [provideTranslocoScope('system-status')],
  loadComponent: () => import('./features/system-status/system-status').then((m) => m.SystemStatus),
};

// Development only. Production builds define ngDevMode as false, so this route and its chunk are removed.
const devRoutes: Route[] =
  typeof ngDevMode === 'undefined' || ngDevMode
    ? [
        {
          path: 'dev/style-guide',
          title: 'titles.styleGuide',
          providers: [provideTranslocoScope('dev')],
          loadComponent: () =>
            import('./features/dev/style-guide/style-guide').then((m) => m.StyleGuide),
        },
      ]
    : [];

const shell = () => import('./layouts/shell/shell').then((m) => m.Shell);

// Your own profile, in both planes (Phase 5). Its strings are in the root files, which both planes load.
const profile: Route = {
  path: 'profile',
  title: 'titles.profile',
  loadComponent: () => import('./features/profile/profile-page').then((m) => m.ProfilePage),
};

// `title` values are translation keys (TranslatedTitleStrategy). Guards only route people; the API enforces access.
export const routes: Routes = [
  {
    path: 'sign-in',
    canActivate: [signedOutGuard],
    loadComponent: () => import('./layouts/auth-layout/auth-layout').then((m) => m.AuthLayout),
    children: [
      {
        path: '',
        title: 'titles.signIn',
        providers: [provideTranslocoScope('auth')],
        loadComponent: () => import('./features/auth/sign-in/sign-in').then((m) => m.SignIn),
      },
    ],
  },
  // Control Panel: its own lazy area under /platform, Platform Admin only (CLAUDE.md §10).
  {
    path: 'platform',
    canActivate: [planeGuard('platform')],
    loadComponent: shell,
    data: { plane: 'platform' },
    children: [
      { ...systemStatus, path: 'system' },
      profile,
      {
        path: '',
        // Control Panel strings (alias: platform), loaded once for every page below.
        providers: [provideTranslocoScope('platform')],
        loadChildren: () =>
          import('./features/platform/platform.routes').then((m) => m.platformRoutes),
      },
    ],
  },
  // Tenant app: tenant users only.
  {
    path: '',
    canActivate: [planeGuard('tenant')],
    loadComponent: shell,
    data: { plane: 'tenant' },
    children: [
      ...devRoutes,
      // The tenant app opens on the requests (Phase 7).
      { path: '', pathMatch: 'full', redirectTo: 'requests' },
      { ...systemStatus, path: 'system' },
      profile,
      {
        path: 'requests',
        children: [
          {
            path: '',
            title: 'titles.requests',
            loadComponent: () =>
              import('./features/requests/request-list').then((m) => m.RequestList),
          },
          {
            // Requesters and Supervisors report problems (D2); the API refuses Technicians too.
            path: 'new',
            title: 'titles.newRequest',
            canActivate: [creatorGuard],
            loadComponent: () =>
              import('./features/requests/request-create').then((m) => m.RequestCreate),
          },
          {
            // The API answers 404 for a request the caller may not see (requirements §4).
            path: ':id',
            title: 'titles.request',
            loadComponent: () =>
              import('./features/requests/request-detail').then((m) => m.RequestDetail),
          },
        ],
      },
      // Supervisor reference data (Phase 6).
      {
        path: 'categories',
        title: 'titles.categories',
        canActivate: [roleGuard('Supervisor')],
        loadComponent: () =>
          import('./features/reference-data/categories-page').then((m) => m.CategoriesPage),
      },
      {
        path: 'locations',
        title: 'titles.locations',
        canActivate: [roleGuard('Supervisor')],
        loadComponent: () =>
          import('./features/reference-data/locations-page').then((m) => m.LocationsPage),
      },
      // Supervisor user management: the Control Panel's user screens, pointed at api/users (Phase 5).
      {
        path: 'users',
        canActivate: [roleGuard('Supervisor')],
        children: [
          {
            path: '',
            title: 'titles.users',
            loadComponent: () =>
              import('./features/users/tenant-users-page').then((m) => m.TenantUsersPage),
          },
          {
            path: ':id',
            title: 'titles.user',
            loadComponent: () => import('./features/users/user-detail').then((m) => m.UserDetail),
          },
        ],
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
