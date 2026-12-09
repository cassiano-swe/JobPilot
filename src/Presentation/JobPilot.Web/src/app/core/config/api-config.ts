import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';

@Injectable({ providedIn: 'root' })
export class ApiConfig {
  readonly loginUrl = this.endpoint(environment.identityApiUrl, 'api/auth/login');
  isProtectedBusinessUrl(value: string): boolean {
    const path = this.endpoint(environment.businessApiUrl, 'api/candidate-profile');
    return value === path || value.startsWith(path + '?');
  }

  private endpoint(base: string, path: string): string {
    return base.replace(/\/+$/, '') + '/' + path;
  }
}
