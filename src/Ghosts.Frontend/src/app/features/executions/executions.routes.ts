import { Routes } from '@angular/router';

export const EXECUTIONS_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('./executions-list.component').then(
        (m) => m.ExecutionsListComponent
      ),
  },
  {
    // An execution is made in Mission Control; GHOSTS no longer makes one.
    path: 'new',
    redirectTo: '',
    pathMatch: 'full',
  },
  {
    path: ':id/map',
    loadComponent: () =>
      import('./execution-map.component').then(
        (m) => m.ExecutionMapComponent
      ),
  },
  {
    path: ':id',
    loadComponent: () =>
      import('./execution-details.component').then(
        (m) => m.ExecutionDetailsComponent
      ),
  },
];
