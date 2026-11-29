import { Routes } from '@angular/router';
import { LoginComponent } from './features/auth/login.component';
import { RequesterPanelComponent } from './features/requester/requester-panel.component';
import { SupportPanelComponent } from './features/support/support-panel.component';
import { roleGuard } from './core/guards/role.guard';

export const routes: Routes = [
  { path: 'login', component: LoginComponent },
  {
    path: 'solicitante',
    component: RequesterPanelComponent,
    canActivate: [roleGuard(['solicitante'])]
  },
  {
    path: 'soporte',
    component: SupportPanelComponent,
    canActivate: [roleGuard(['admin_general', 'jefe_practicas'])]
  },
  { path: '', redirectTo: 'login', pathMatch: 'full' },
  { path: '**', redirectTo: 'login' }
];
