import { DatePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AccountComponent } from '../auth/account.component';
import { AuthService } from '../auth/auth.service';
import { CustomersComponent } from '../customers/customers.component';
import { ServiceRequestsComponent } from '../service-requests/service-requests.component';
import { VehiclesComponent } from '../vehicles/vehicles.component';

const modules = [
  { label: 'Dashboard', path: '/dashboard', permission: 'workspace.read' },
  { label: 'Customers', path: '/customers', permission: 'customers.read' },
  { label: 'Vehicles', path: '/vehicles', permission: 'vehicles.read' },
  { label: 'Service requests', path: '/service-requests', permission: 'service-requests.read' },
  { label: 'Account', path: '/account', permission: 'account.self' },
];

@Component({
  selector: 'app-dashboard',
  imports: [DatePipe, RouterLink, AccountComponent, CustomersComponent, VehiclesComponent, ServiceRequestsComponent],
  templateUrl: './dashboard.component.html',
  styleUrl: './dashboard.component.css',
})
export class DashboardComponent {
  readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly activeModule = inject(ActivatedRoute).snapshot.data['module'] ?? 'Dashboard';
  readonly modules = computed(() => modules.filter(module => this.auth.can(module.permission)));
  readonly today = new Date();

  selectModule(path: string): void { void this.router.navigateByUrl(path); }
}
