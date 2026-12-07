import { Routes } from '@angular/router';

export const SCENARIOS_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () => import('./scenarios-list/scenarios-list.component').then(m => m.ScenariosListComponent)
  },
  {
    path: ':id/:tab',
    redirectTo: ':id'
  },
  {
    path: ':id',
    loadComponent: () => import('./scenario-view/scenario-view.component').then(m => m.ScenarioViewComponent)
  }
];
