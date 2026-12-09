import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';

@Injectable({ providedIn: 'root' })
export class ApiConfig {
  readonly loginUrl = this.endpoint(environment.identityApiUrl, 'api/auth/login');
  isProtectedBusinessUrl(_value: string): boolean {
    return false;
  }

  private endpoint(base: string, path: string): string {
    return base.replace(/\/+$/, '') + '/' + path;
  }
}
