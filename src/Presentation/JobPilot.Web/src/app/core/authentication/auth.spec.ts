import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { ApiConfig } from '../config/api-config';
import { authInterceptor } from '../interceptors/auth.interceptor';
import { AuthService } from './auth.service';
import { AuthState } from './auth.state';

describe('Authentication', () => {
  let auth: AuthService;
  let state: AuthState;
  let http: HttpTestingController;
  let client: HttpClient;
  let navigate: jasmine.Spy;
  let config: ApiConfig;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    state = TestBed.inject(AuthState);
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
    config = TestBed.inject(ApiConfig);
    navigate = spyOn(TestBed.inject(Router), 'navigateByUrl').and.resolveTo(true);
  });

  afterEach(() => {
    state.clear();
    http.verify();
  });

  function login() {
    const result = jasmine.createSpy('login result');
    const credentials = { email: 'user@example.test', password: ' exact password ' };
    auth.login(credentials).subscribe(result);
    const request = http.expectOne({ method: 'POST', url: config.loginUrl });
    expect(request.request.body).toEqual(credentials);
    expect(request.request.headers.has('Authorization')).toBeFalse();
    return { request, result };
  }

  function establish(expiresIn = 10): string {
    const { request, result } = login();
    const claims = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 60 })).replace(/=+$/, '');
    const header = btoa(JSON.stringify({ alg: 'HS256' })).replace(/=+$/, '');
    const accessToken = header + '.' + claims + '.c2ln';
    request.flush({ accessToken, tokenType: 'Bearer', expiresIn });
    expect(result).toHaveBeenCalledOnceWith({ kind: 'success' });
    return accessToken;
  }

  it('starts anonymous and expires in memory while idle', fakeAsync(() => {
    const storage = spyOn(Storage.prototype, 'setItem');
    expect(state.authenticated()).toBeFalse();
    establish(2);
    expect(state.authenticated()).toBeTrue();
    tick(2000);
    expect(state.authenticated()).toBeFalse();
    expect(navigate).toHaveBeenCalledOnceWith('/login', { replaceUrl: true });
    expect(storage).not.toHaveBeenCalled();
  }));

  it('cancels old timers and ignores a login response after logout', fakeAsync(() => {
    establish(2);
    tick(1000);
    const accessToken = establish();
    tick(1000);
    expect(state.authenticated()).toBeTrue();
    expect(navigate).not.toHaveBeenCalled();
    const stale = login();
    auth.logout();
    stale.request.flush({ accessToken, tokenType: 'Bearer', expiresIn: 10 });
    tick(10000);
    expect(stale.result).toHaveBeenCalledOnceWith({ kind: 'cancelled' });
    expect(state.authenticated()).toBeFalse();
    expect(navigate).toHaveBeenCalledTimes(1);
  }));

  it('rejects a malformed success response', () => {
    const { request, result } = login();
    request.flush({ accessToken: 'not-a-jwt', tokenType: 'Bearer', expiresIn: 60 });
    expect(result).toHaveBeenCalledOnceWith({ kind: 'unexpected' });
    expect(state.authenticated()).toBeFalse();
  });

  for (const [status, kind] of [[400, 'validation'], [401, 'credentials'], [500, 'unexpected']] as const) {
    it(`maps login HTTP ${status} to ${kind} without a global redirect`, () => {
      const { request, result } = login();
      request.flush({ detail: 'Raw server message' }, { status, statusText: 'Error' });
      expect(result).toHaveBeenCalledOnceWith({ kind });
      expect(navigate).not.toHaveBeenCalled();
    });
  }

  it('handles network errors and Retry-After on rate limit failures', () => {
    const network = login();
    network.request.error(new ProgressEvent('error'));
    expect(network.result).toHaveBeenCalledOnceWith({ kind: 'network' });
    const limited = login();
    limited.request.flush(null, { status: 429, statusText: 'Too Many Requests',
      headers: { 'Retry-After': '23' } });
    expect(limited.result).toHaveBeenCalledOnceWith({ kind: 'rate-limited', retryAt: jasmine.any(Number) });
    expect(limited.result.calls.mostRecent().args[0].retryAt).toBeGreaterThan(Date.now() + 22000);
  });

  it('scopes the bearer and preserves other headers', () => {
    const token = establish();
    const protectedUrl = '/business-api/api/protected';
    spyOn(config, 'isProtectedBusinessUrl').and.callFake(url => url === protectedUrl);
    client.get(protectedUrl, { headers: { 'Accept-Language': 'en' } }).subscribe();
    const match = http.expectOne(protectedUrl);
    expect(match.request.headers.get('Authorization')).toBe('Bearer ' + token);
    expect(match.request.headers.get('Accept-Language')).toBe('en');
    match.flush(null);
    for (const url of [
      config.loginUrl, '/business-api-other/api/protected', '/assets/logo.svg',
      'https://example.invalid/business-api/api/protected', '/business-api/api/examples/calculate-percentage',
    ]) {
      client.get(url).subscribe();
      const request = http.expectOne(url);
      expect(request.request.headers.has('Authorization')).toBeFalse();
      request.flush(null);
    }
  });

  it('matches only the configured candidate profile and resume routes', () => {
    const token = establish();
    client.get('/business-api/api/candidate-profile').subscribe();
    const request = http.expectOne('/business-api/api/candidate-profile');
    expect(request.request.headers.get('Authorization')).toBe('Bearer ' + token);
    request.flush(null);
    for (const [method, url] of [
      ['GET', '/business-api/api/resumes?limit=50&offset=0'],
      ['POST', '/business-api/api/resumes'],
      ['PUT', '/business-api/api/resumes/00000000-0000-0000-0000-000000000001'],
      ['DELETE', '/business-api/api/resumes/00000000-0000-0000-0000-000000000001?version=1'],
      ['GET', '/business-api/api/search-profiles?limit=50&offset=0'],
      ['POST', '/business-api/api/search-profiles'],
      ['PUT', '/business-api/api/search-profiles/00000000-0000-0000-0000-000000000001/active'],
      ['DELETE', '/business-api/api/search-profiles/00000000-0000-0000-0000-000000000001?version=1'],
      ['POST', '/business-api/api/search-profiles/00000000-0000-0000-0000-000000000001/matches/refresh'],
      ['POST', '/business-api/api/matches/00000000-0000-0000-0000-000000000001/dismiss'],
      ['GET', '/business-api/api/jobs?limit=50'],
      ['POST', '/business-api/api/job-discovery/run'],
      ['POST', '/business-api/api/job-discovery/linkedin-alerts'],
    ]) {
      client.request(method, url).subscribe();
      const resumeRequest = http.expectOne({ method, url });
      expect(resumeRequest.request.headers.get('Authorization')).toBe('Bearer ' + token);
      resumeRequest.flush(null);
    }
    expect(config.isProtectedBusinessUrl('/business-api/api/candidate-profile')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/candidate-profile?x=1')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/candidate-profile-other')).toBeFalse();
    expect(config.isProtectedBusinessUrl('/business-api/api/resumes')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/resumes?limit=1')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/resumes/id/default')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/resumes-other')).toBeFalse();
    expect(config.isProtectedBusinessUrl('/business-api/api/search-profiles')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/search-profiles?limit=1')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/search-profiles/id/active')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/search-profiles-other')).toBeFalse();
    expect(config.isProtectedBusinessUrl('https://example.invalid/business-api/api/candidate-profile')).toBeFalse();
    expect(config.isProtectedBusinessUrl('https://example.invalid/business-api/api/resumes')).toBeFalse();
    expect(config.isProtectedBusinessUrl('https://example.invalid/business-api/api/search-profiles')).toBeFalse();
    expect(config.isProtectedBusinessUrl('/business-api/api/matches/id/dismiss')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/matches-other/id/dismiss')).toBeFalse();
    expect(config.isProtectedBusinessUrl('https://example.invalid/business-api/api/matches/id/dismiss')).toBeFalse();
    expect(config.isProtectedBusinessUrl('/business-api/api/jobs-other')).toBeFalse();
    expect(config.isProtectedBusinessUrl('/business-api/api/job-discovery/run-other')).toBeFalse();
    expect(config.isProtectedBusinessUrl('/business-api/api/job-discovery/linkedin-alerts')).toBeTrue();
    expect(config.isProtectedBusinessUrl('/business-api/api/job-discovery-other/linkedin-alerts')).toBeFalse();
    expect(config.isProtectedBusinessUrl('https://example.invalid/business-api/api/jobs')).toBeFalse();
    expect(config.isProtectedBusinessUrl('https://example.invalid/business-api/api/job-discovery/run')).toBeFalse();
  });

  it('omits credentials on an expired session before its timer runs', () => {
    spyOn(config, 'isProtectedBusinessUrl').and.returnValue(true);
    establish();
    const expiresAt = state.current()!.expiresAt;
    spyOn(Date, 'now').and.returnValue(expiresAt + 1);
    client.get('/business-api/api/protected').subscribe();
    const request = http.expectOne('/business-api/api/protected');
    expect(request.request.headers.has('Authorization')).toBeFalse();
    request.flush([]);
  });

  it('preserves errors and only logs out for the first current protected 401', () => {
    spyOn(config, 'isProtectedBusinessUrl').and.callFake(url => url === '/business-api/api/protected');
    function send() {
      const error = jasmine.createSpy('request error');
      client.get('/business-api/api/protected').subscribe({ error });
      return { request: http.expectOne('/business-api/api/protected'), error };
    }
    establish();
    const stale = send();
    establish();
    stale.request.flush(null, { status: 401, statusText: 'Error' });
    expect(state.authenticated()).toBeTrue();
    for (const status of [403, 409]) {
      const { request, error } = send();
      request.flush(null, { status, statusText: 'Error' });
      expect(error.calls.mostRecent().args[0].status).toBe(status);
      expect(state.authenticated()).toBeTrue();
    }
    for (const call of [send(), send()]) {
      call.request.flush(null, { status: 401, statusText: 'Error' });
      expect(call.error.calls.mostRecent().args[0].status).toBe(401);
    }
    expect(state.authenticated()).toBeFalse();
    expect(navigate).toHaveBeenCalledTimes(1);
  });
});
