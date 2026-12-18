import { Routes } from '@angular/router';
import { LoginComponent } from './login/login.component';
import { DashboardComponent } from './dashboard/dashboard.component';

export const routes: Routes = [
  { path: '', component: LoginComponent, title: 'Sign in | AutoCare360' },
  { path: 'dashboard', component: DashboardComponent, title: 'Dashboard | AutoCare360' },
  { path: 'customers', component: DashboardComponent, data: { module: 'Customers' }, title: 'Customers | AutoCare360' },
  { path: 'vehicles', component: DashboardComponent, data: { module: 'Vehicles' }, title: 'Vehicles | AutoCare360' },
  { path: '**', redirectTo: '' },
];
