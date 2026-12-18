import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Vehicle, VehicleDetails, VehiclePage, VehicleQuery } from './vehicle.models';

@Injectable({ providedIn: 'root' })
export class VehicleService {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/v1/vehicles';

  list(query: VehicleQuery) {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== '' && value !== null) params = params.set(key, value);
    }
    return this.http.get<VehiclePage>(this.url, { params });
  }

  get(id: string) {
    return this.http.get<Vehicle>(this.vehicleUrl(id));
  }

  create(request: VehicleDetails & { customerId: string }) {
    return this.http.post<Vehicle>(this.url, request);
  }

  update(id: string, request: VehicleDetails) {
    return this.http.put<Vehicle>(this.vehicleUrl(id), request);
  }

  delete(id: string) {
    return this.http.delete<void>(this.vehicleUrl(id));
  }

  private vehicleUrl(id: string) {
    return this.url + '/' + encodeURIComponent(id);
  }
}
