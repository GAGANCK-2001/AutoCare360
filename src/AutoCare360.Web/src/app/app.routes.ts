import { Component } from '@angular/core';
import { RouterLink, Routes } from '@angular/router';
import { LoginComponent } from './login/login.component';
import { DashboardComponent } from './dashboard/dashboard.component';
import { requirePermission } from './auth/auth.guard';
import { PlatformSignInComponent } from './platform/platform-sign-in.component';

@Component({
  imports: [RouterLink],
  template: '<main><h1>Access denied</h1><p>Your account does not have permission to open this page.</p><a routerLink="/dashboard">Return to dashboard</a></main>',
})
class AccessDeniedComponent {}

export const routes: Routes = [
  { path: '', pathMatch: 'full', component: LoginComponent, title: 'Sign in | AutoCare360' },
  { path: 'platform', component: PlatformSignInComponent, title: 'Platform sign in | AutoCare360' },
  { path: 'dashboard', component: DashboardComponent, canActivate: [requirePermission('workspace.read')], title: 'Dashboard | AutoCare360' },
  { path: 'customers', component: DashboardComponent, canActivate: [requirePermission('customers.read')], data: { module: 'Customers' }, title: 'Customers | AutoCare360' },
  { path: 'vehicles', component: DashboardComponent, canActivate: [requirePermission('vehicles.read')], data: { module: 'Vehicles' }, title: 'Vehicles | AutoCare360' },
  { path: 'service-requests', component: DashboardComponent, canActivate: [requirePermission('service-requests.read')], data: { module: 'Service requests' }, title: 'Service requests | AutoCare360' },
  { path: 'repair-orders', component: DashboardComponent, canActivate: [requirePermission('repair-orders.read')], data: { module: 'Repair orders' }, title: 'Repair orders | AutoCare360' },
  { path: 'estimates', component: DashboardComponent, canActivate: [requirePermission('estimates.read')], data: { module: 'Estimates' }, title: 'Estimates | AutoCare360' },
  { path: 'claims', component: DashboardComponent, canActivate: [requirePermission('claims.read')], data: { module: 'Claims' }, title: 'Claims | AutoCare360' },
  { path: 'work-executions', component: DashboardComponent, canActivate: [requirePermission('work-execution.read')], data: { module: 'Work execution' }, title: 'Work execution | AutoCare360' },
  { path: 'inventory', component: DashboardComponent, canActivate: [requirePermission('inventory.read')], data: { module: 'Inventory' }, title: 'Inventory | AutoCare360' },
  { path: 'service-history', component: DashboardComponent, canActivate: [requirePermission('service-history.read')], data: { module: 'Service history' }, title: 'Service history | AutoCare360' },
  { path: 'vehicle-deliveries', component: DashboardComponent, canActivate: [requirePermission('vehicle-delivery.read')], data: { module: 'Vehicle delivery' }, title: 'Vehicle delivery | AutoCare360' },
  { path: 'billing', component: DashboardComponent, canActivate: [requirePermission('billing.read')], data: { module: 'Billing' }, title: 'Billing | AutoCare360' },
  { path: 'garage-administration', component: DashboardComponent, canActivate: [requirePermission('users.read')], data: { module: 'Garage administration' }, title: 'Garage administration | AutoCare360' },
  { path: 'account', component: DashboardComponent, canActivate: [requirePermission('account.self')], data: { module: 'Account' }, title: 'Account | AutoCare360' },
  { path: 'access-denied', component: AccessDeniedComponent, title: 'Access denied | AutoCare360' },
  { path: '**', redirectTo: '' },
];
