import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';

interface ServiceRecord {
  customer: string;
  phone: string;
  vehicle: string;
  registration: string;
  repairOrder: string;
  claim: string;
  status: string;
  insurance: string;
  location: string;
  estimate: number;
  received: string;
  completion: string;
}

type RecordKey = keyof ServiceRecord;

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  templateUrl: './dashboard.component.html',
  styleUrl: './dashboard.component.css',
})
export class DashboardComponent {
  @ViewChild('customerDialog') customerDialog!: ElementRef<HTMLDialogElement>;

  readonly modules = [
    'Dashboard', 'Customers', 'Vehicles', 'Service Requests', 'Repair Orders',
    'Estimates', 'Claims', 'Inventory', 'Reports', 'Administration',
  ];
  readonly today = new Date();
  readonly previewUser = sessionStorage.getItem('autocare360.previewUser') || 'Preview User';
  readonly previewTenant = sessionStorage.getItem('autocare360.previewTenant') || 'Demo Garage';
  readonly records: ServiceRecord[] = [
    { customer: 'Aarav Mehta', phone: '98765 43210', vehicle: '2022 Hyundai Creta', registration: 'KA 03 MN 4821', repairOrder: 'RO-24018', claim: 'CLM-5082', status: 'In Progress', insurance: 'HDFC ERGO', location: 'Central Workshop', estimate: 38450, received: '2026-10-10', completion: '2026-10-13' },
    { customer: 'Priya Nair', phone: '98450 12345', vehicle: '2020 Honda City', registration: 'KA 05 AB 7362', repairOrder: 'RO-24017', claim: 'CLM-5079', status: 'Waiting for Parts', insurance: 'ICICI Lombard', location: 'North Garage', estimate: 21700, received: '2026-10-10', completion: '2026-10-15' },
    { customer: 'Kabir Shah', phone: '99001 22446', vehicle: '2023 Maruti Baleno', registration: 'KA 01 CD 1188', repairOrder: 'RO-24016', claim: '', status: 'Estimate', insurance: 'Bajaj Allianz', location: 'Central Workshop', estimate: 12800, received: '2026-10-09', completion: '2026-10-12' },
    { customer: 'Ananya Rao', phone: '98451 99220', vehicle: '2019 Tata Nexon', registration: 'KA 04 EF 9041', repairOrder: 'RO-24015', claim: 'CLM-5071', status: 'Ready for Pickup', insurance: 'New India Assurance', location: 'East Service Hub', estimate: 46300, received: '2026-10-08', completion: '2026-10-11' },
    { customer: 'Rohan Iyer', phone: '99860 77123', vehicle: '2021 Kia Seltos', registration: 'KA 03 GH 6629', repairOrder: 'RO-24014', claim: 'CLM-5068', status: 'In Progress', insurance: 'HDFC ERGO', location: 'North Garage', estimate: 29500, received: '2026-10-08', completion: '2026-10-14' },
    { customer: 'Meera Kulkarni', phone: '98440 61234', vehicle: '2018 Toyota Innova', registration: 'KA 51 JK 2017', repairOrder: 'RO-24013', claim: '', status: 'Estimate', insurance: 'Owner Pay', location: 'Central Workshop', estimate: 17600, received: '2026-10-07', completion: '2026-10-12' },
    { customer: 'Dev Malhotra', phone: '99002 45128', vehicle: '2024 Mahindra XUV700', registration: 'KA 03 LM 5316', repairOrder: 'RO-24012', claim: 'CLM-5051', status: 'Waiting for Parts', insurance: 'Tata AIG', location: 'East Service Hub', estimate: 78200, received: '2026-10-06', completion: '2026-10-16' },
    { customer: 'Ishita Bose', phone: '98455 38017', vehicle: '2020 Renault Duster', registration: 'KA 02 NP 8094', repairOrder: 'RO-24011', claim: '', status: 'In Progress', insurance: 'Owner Pay', location: 'Central Workshop', estimate: 9400, received: '2026-10-05', completion: '2026-10-12' },
    { customer: 'Arjun Reddy', phone: '99864 11003', vehicle: '2021 Volkswagen Polo', registration: 'KA 03 QR 7412', repairOrder: 'RO-24010', claim: 'CLM-5034', status: 'Ready for Pickup', insurance: 'ICICI Lombard', location: 'North Garage', estimate: 33200, received: '2026-10-04', completion: '2026-10-10' },
    { customer: 'Sara Thomas', phone: '98452 84016', vehicle: '2022 Skoda Slavia', registration: 'KA 05 ST 4409', repairOrder: 'RO-24009', claim: 'CLM-5022', status: 'In Progress', insurance: 'Bajaj Allianz', location: 'East Service Hub', estimate: 24900, received: '2026-10-03', completion: '2026-10-12' },
    { customer: 'Nikhil Das', phone: '99004 21508', vehicle: '2017 Ford EcoSport', registration: 'KA 01 UV 9920', repairOrder: 'RO-24008', claim: '', status: 'Estimate', insurance: 'Owner Pay', location: 'Central Workshop', estimate: 11500, received: '2026-10-02', completion: '2026-10-11' },
    { customer: 'Tara Menon', phone: '98456 50660', vehicle: '2023 MG Hector', registration: 'KA 03 WX 2176', repairOrder: 'RO-24007', claim: 'CLM-4998', status: 'Waiting for Parts', insurance: 'New India Assurance', location: 'North Garage', estimate: 58600, received: '2026-10-01', completion: '2026-10-14' },
  ];

  readonly moduleDetails: Record<string, { icon: string; title: string; description: string }> = {
    Customers: { icon: '♙', title: 'Customer records', description: 'Customer creation uses the existing API. Customer listing is not yet exposed by the API.' },
    Vehicles: { icon: '▣', title: 'Vehicle records', description: 'Vehicle registration and vehicle search are not connected to API endpoints yet.' },
    'Service Requests': { icon: '⌕', title: 'Service request workspace', description: 'Service request creation, filtering, and records are not connected to API endpoints yet.' },
    'Repair Orders': { icon: '⚙', title: 'Repair order workspace', description: 'Repair order creation, filtering, and records are not connected to API endpoints yet.' },
    Estimates: { icon: '▤', title: 'Estimate workspace', description: 'Estimate creation, approval, and records are not connected to API endpoints yet.' },
    Claims: { icon: '◈', title: 'Claims workspace', description: 'Claim intake, processing, and records are not connected to API endpoints yet.' },
    Inventory: { icon: '▦', title: 'Inventory workspace', description: 'Parts inventory and stock management are not connected to API endpoints yet.' },
    Reports: { icon: '▥', title: 'Reports workspace', description: 'Reporting data and exports are not connected to API endpoints yet.' },
    Administration: { icon: '⚙', title: 'Administration workspace', description: 'User roles, permissions, locations, and garage settings are not connected to API endpoints yet.' },
  };

  activeModule = 'Dashboard';
  searchExpanded = true;
  page = 1;
  pageSize = 10;
  sortKey: RecordKey = 'received';
  sortDirection = -1;
  toastMessage = '';
  customerError = '';
  savingCustomer = false;
  filters = this.emptyFilters();
  customer = { firstName: '', lastName: '', email: '', phoneNumber: '' };

  constructor(private readonly http: HttpClient, private readonly router: Router) {}

  get isDashboard(): boolean { return this.activeModule === 'Dashboard'; }

  get filteredRecords(): ServiceRecord[] {
    const f = this.filters;
    return this.records.filter(record =>
      record.customer.toLowerCase().includes(f.customer.toLowerCase()) &&
      record.phone.toLowerCase().includes(f.phone.toLowerCase()) &&
      record.repairOrder.toLowerCase().includes(f.repairOrder.toLowerCase()) &&
      record.registration.toLowerCase().includes(f.registration.toLowerCase()) &&
      record.claim.toLowerCase().includes(f.claim.toLowerCase()) &&
      (!f.status || record.status === f.status) &&
      record.insurance.toLowerCase().includes(f.insurance.toLowerCase()) &&
      record.location.toLowerCase().includes(f.location.toLowerCase()) &&
      (!f.from || record.received >= f.from) &&
      (!f.to || record.received <= f.to),
    ).sort((a, b) => {
      const left = a[this.sortKey];
      const right = b[this.sortKey];
      const order = typeof left === 'number' && typeof right === 'number'
        ? left - right
        : String(left).localeCompare(String(right));
      return order * this.sortDirection;
    });
  }

  get pagedRecords(): ServiceRecord[] {
    const start = (this.page - 1) * this.pageSize;
    return this.filteredRecords.slice(start, start + this.pageSize);
  }

  get pageCount(): number { return Math.max(1, Math.ceil(this.filteredRecords.length / this.pageSize)); }
  get pageStart(): number { return this.filteredRecords.length ? (this.page - 1) * this.pageSize + 1 : 0; }
  get pageEnd(): number { return Math.min(this.page * this.pageSize, this.filteredRecords.length); }

  selectModule(module: string): void {
    this.activeModule = module;
  }

  applyFilters(): void { this.page = 1; }

  resetFilters(): void {
    this.filters = this.emptyFilters();
    this.page = 1;
  }

  sortBy(key: RecordKey): void {
    this.sortDirection = this.sortKey === key ? -this.sortDirection : 1;
    this.sortKey = key;
    this.page = 1;
  }

  statusClass(status: string): string {
    if (status === 'Estimate') return 'status-estimate';
    if (status === 'In Progress') return 'status-inprogress';
    if (status === 'Ready for Pickup') return 'status-ready';
    return 'status-parts';
  }

  setPageSize(value: string): void {
    this.pageSize = Number(value);
    this.page = 1;
  }

  changePage(offset: number): void {
    this.page = Math.min(this.pageCount, Math.max(1, this.page + offset));
  }

  openCustomerDialog(): void {
    this.customerError = '';
    this.customerDialog.nativeElement.showModal();
  }

  closeCustomerDialog(): void { this.customerDialog.nativeElement.close(); }

  saveCustomer(): void {
    this.savingCustomer = true;
    this.customerError = '';
    this.http.post('/api/v1/customers', this.customer).subscribe({
      next: () => {
        this.closeCustomerDialog();
        this.customer = { firstName: '', lastName: '', email: '', phoneNumber: '' };
        this.showToast('Customer was created through the existing customer API.');
        this.savingCustomer = false;
      },
      error: () => {
        this.customerError = 'Could not save the customer. Check that the API and database are available.';
        this.savingCustomer = false;
      },
    });
  }

  runUnavailableAction(action: string): void {
    const messages: Record<string, string> = {
      vehicle: 'Vehicle registration is not connected to an API endpoint yet.',
      request: 'Service request creation is not connected to an API endpoint yet.',
      repair: 'Repair order creation is not connected to an API endpoint yet.',
    };
    this.showToast(messages[action] ?? 'This action is not connected yet.');
  }

  logout(): void {
    sessionStorage.removeItem('autocare360.previewUser');
    sessionStorage.removeItem('autocare360.previewTenant');
    void this.router.navigateByUrl('/');
  }

  private showToast(message: string): void {
    this.toastMessage = message;
    window.setTimeout(() => {
      if (this.toastMessage === message) this.toastMessage = '';
    }, 4200);
  }

  private emptyFilters() {
    return { customer: '', phone: '', repairOrder: '', registration: '', claim: '', status: '', insurance: '', location: '', from: '', to: '' };
  }
}
