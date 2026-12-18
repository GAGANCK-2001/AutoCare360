export interface VehicleDetails {
  registrationNumber: string;
  make: string;
  model: string;
  year: number;
}

export interface Vehicle extends VehicleDetails {
  id: string;
  customerId: string;
  customerName: string;
  createdAtUtc: string;
  updatedAtUtc: string | null;
}

export interface VehiclePage {
  items: Vehicle[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasPreviousPage: boolean;
  hasNextPage: boolean;
}

export interface VehicleQuery {
  search: string;
  customerId: string;
  make: string;
  model: string;
  year: number | null;
  sortBy: 'registrationNumber' | 'make' | 'model' | 'year' | 'createdAtUtc';
  sortDirection: 'asc' | 'desc';
  pageNumber: number;
  pageSize: number;
}
