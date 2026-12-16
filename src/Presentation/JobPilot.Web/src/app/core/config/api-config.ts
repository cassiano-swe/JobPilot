import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';

@Injectable({ providedIn: 'root' })
export class ApiConfig {
  readonly loginUrl = this.endpoint(environment.identityApiUrl, 'api/auth/login');
  isProtectedBusinessUrl(value: string): boolean {
    const profile = this.endpoint(environment.businessApiUrl, 'api/candidate-profile');
    const resumes = this.endpoint(environment.businessApiUrl, 'api/resumes');
    const searchProfiles = this.endpoint(environment.businessApiUrl, 'api/search-profiles');
    return value === profile || value.startsWith(profile + '?') ||
      value === resumes || value.startsWith(resumes + '?') || value.startsWith(resumes + '/') ||
      value === searchProfiles || value.startsWith(searchProfiles + '?') || value.startsWith(searchProfiles + '/');
  }

  private endpoint(base: string, path: string): string {
    return base.replace(/\/+$/, '') + '/' + path;
  }
}
