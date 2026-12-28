import { HistoryWorkspaceComponent } from '../service-history/history-workspace.component';
import { DeliveryWorkspaceComponent } from '../vehicle-delivery/delivery-workspace.component';
import { WorkWorkspaceComponent } from '../work-execution/work-workspace.component';
import { BillingWorkspaceComponent } from '../billing/billing-workspace.component';
import { DatePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { InventoryWorkspaceComponent } from '../inventory/inventory-workspace.component';
import { ClaimsWorkspaceComponent } from '../claims/claims-workspace.component';
import { GarageAdministrationComponent } from '../garage-administration/garage-administration.component';
import { AccountComponent } from '../auth/account.component';
import { AuthService } from '../auth/auth.service';
import { CustomersComponent } from '../customers/customers.component';
import { ServiceRequestsComponent } from '../service-requests/service-requests.component';
import { EstimateWorkspaceComponent } from '../estimates/estimate-workspace.component';
import { RepairOrdersComponent } from '../repair-orders/repair-orders.component';
import { VehiclesComponent } from '../vehicles/vehicles.component';
import { DashboardOverviewComponent } from './dashboard-overview.component';

const modules = [
  { label: 'Dashboard', path: '/dashboard', permission: 'workspace.read' },
  { label: 'Customers', path: '/customers', permission: 'customers.read' },
  { label: 'Vehicles', path: '/vehicles', permission: 'vehicles.read' },
  { label: 'Service requests', path: '/service-requests', permission: 'service-requests.read' },
  { label: 'Repair orders', path: '/repair-orders', permission: 'repair-orders.read' },
  { label: 'Estimates', path: '/estimates', permission: 'estimates.read' },
  { label: 'Claims', path: '/claims', permission: 'claims.read' },
  { label: 'Work execution', path: '/work-executions', permission: 'work-execution.read' },
  { label: 'Inventory', path: '/inventory', permission: 'inventory.read' },
  { label: 'Vehicle delivery', path: '/vehicle-deliveries', permission: 'vehicle-delivery.read' },
  { label: 'Service history', path: '/service-history', permission: 'service-history.read' },
  { label: 'Billing', path: '/billing', permission: 'billing.read' },
  { label: 'Garage administration', path: '/garage-administration', permission: 'users.read' },
  { label: 'Account', path: '/account', permission: 'account.self' },
];

@Component({
  selector: 'app-dashboard',
  imports: [GarageAdministrationComponent, DashboardOverviewComponent, HistoryWorkspaceComponent, DeliveryWorkspaceComponent, BillingWorkspaceComponent, WorkWorkspaceComponent, DatePipe, RouterLink, InventoryWorkspaceComponent, ClaimsWorkspaceComponent, AccountComponent, CustomersComponent, VehiclesComponent, ServiceRequestsComponent, RepairOrdersComponent, EstimateWorkspaceComponent],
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
