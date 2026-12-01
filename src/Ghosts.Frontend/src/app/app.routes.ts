import { Routes } from '@angular/router';
import { requirePermission } from './core/services/permission.guard';

export const routes: Routes = [
  {
    path: '',
    loadChildren: () => import('./features/home/home.routes').then(m => m.HOME_ROUTES)
  },
  {
    path: 'objectives',
    canActivate: [requirePermission('ViewObjectives')],
    loadChildren: () => import('./features/objectives/objectives.routes').then(m => m.OBJECTIVES_ROUTES)
  },
  {
    path: 'scenarios/:id/builder',
    loadChildren: () => import('./features/scenario-builder/scenario-builder.routes').then(m => m.SCENARIO_BUILDER_ROUTES)
  },
  {
    path: 'scenarios',
    loadChildren: () => import('./features/scenarios/scenarios.routes').then(m => m.SCENARIOS_ROUTES)
  },
  {
    path: 'executions',
    loadChildren: () => import('./features/executions/executions.routes').then(m => m.EXECUTIONS_ROUTES)
  },
  {
    path: 'assessment',
    loadChildren: () => import('./features/assessment/assessment.routes').then(m => m.ASSESSMENT_ROUTES)
  },
  {
    path: 'machines',
    canActivate: [requirePermission('ViewMachines')],
    loadChildren: () => import('./features/machines/machines.routes').then(m => m.MACHINES_ROUTES)
  },
  {
    path: 'machine-groups',
    canActivate: [requirePermission('ViewMachines')],
    loadChildren: () => import('./features/machine-groups/machine-groups.routes').then(m => m.MACHINE_GROUPS_ROUTES)
  },
  {
    path: 'timelines',
    canActivate: [requirePermission('ViewTimelines', 'ViewSavedTimelines')],
    loadChildren: () => import('./features/timelines/timelines.routes').then(m => m.TIMELINES_ROUTES)
  },
  {
    path: 'npcs',
    canActivate: [requirePermission('ViewNpcs')],
    loadChildren: () => import('./features/npcs/npcs.routes').then(m => m.NPCS_ROUTES)
  },
  {
    path: 'n8n-workflows',
    canActivate: [requirePermission('ManageAnimations')],
    loadChildren: () => import('./features/n8n-workflows/n8n-workflows.routes').then(m => m.N8N_WORKFLOWS_ROUTES)
  },
  {
    path: 'activities',
    canActivate: [requirePermission('ViewNpcs')],
    loadChildren: () => import('./features/activities/activities.routes').then(m => m.ACTIVITIES_ROUTES)
  },
  {
    path: 'social',
    canActivate: [requirePermission('ViewNpcs')],
    loadChildren: () => import('./features/social/social.routes').then(m => m.SOCIAL_ROUTES)
  },
  {
    path: 'users',
    canActivate: [requirePermission('ManageUsers')],
    loadComponent: () => import('./features/users/users.component').then(m => m.UsersComponent)
  },
  {
    path: 'no-access',
    loadComponent: () => import('./features/no-access/no-access.component').then(m => m.NoAccessComponent)
  },
  {
    path: 'login',
    loadComponent: () => import('./features/login/login.component').then(m => m.LoginComponent)
  },
  {
    path: '**',
    redirectTo: ''
  }
];
