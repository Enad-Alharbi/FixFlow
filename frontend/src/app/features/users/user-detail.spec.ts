import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService, CurrentUser } from '../../core/auth/auth.service';
import { provideTestTranslations } from '../../core/i18n/testing';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { UserDetail } from './user-detail';
import { OWN_TENANT_USERS_URL, UserDetails, accountState, tenantUsersUrl } from './users.api';
import { TENANTS_URL } from '../platform/tenants/tenants.api';

const base: UserDetails = {
  id: 'u1',
  tenantId: 't1',
  userName: 'sara',
  email: 'sara@example.com',
  displayName: 'Sara',
  phone: null,
  role: 'Supervisor',
  isActive: true,
  isDeleted: false,
  deletedAt: null,
  lockoutEnd: null,
  lastSignInAt: null,
};

describe('accountState', () => {
  it('reports the state that matters most', () => {
    const future = new Date(Date.now() + 60_000).toISOString();
    const past = new Date(Date.now() - 60_000).toISOString();
    expect(accountState({ ...base, isDeleted: true, isActive: false, lockoutEnd: future })).toBe(
      'deleted',
    );
    expect(accountState({ ...base, isActive: false, lockoutEnd: future })).toBe('deactivated');
    expect(accountState({ ...base, lockoutEnd: future })).toBe('locked');
    expect(accountState({ ...base, lockoutEnd: past })).toBe('active'); // an expired lock is no lock
  });
});

const admin = { id: 'admin', role: 'PlatformAdmin', tenant: null } as unknown as CurrentUser;
const supervisor = {
  id: 'u1',
  role: 'Supervisor',
  tenant: { id: 't1', name: 'Acme' },
} as unknown as CurrentUser;

describe('UserDetail', () => {
  /** `as` picks the plane: the admin's Control Panel URLs, or a Supervisor's api/users. */
  async function render(user: UserDetails, as: CurrentUser = admin) {
    const isAdmin = as.role === 'PlatformAdmin';
    TestBed.configureTestingModule({
      imports: [UserDetail],
      providers: [
        provideTestTranslations(),
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Confirm, useValue: { ask: () => Promise.resolve(true) } },
        { provide: AuthService, useValue: { user: signal(as), isPlatformAdmin: signal(isAdmin) } },
      ],
    });
    const fixture = TestBed.createComponent(UserDetail);
    if (isAdmin) fixture.componentRef.setInput('tenantId', 't1');
    fixture.componentRef.setInput('id', 'u1');
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    const url = `${isAdmin ? tenantUsersUrl('t1') : OWN_TENANT_USERS_URL}/u1`;
    http.expectOne(url).flush(user);
    if (isAdmin) http.expectOne(`${TENANTS_URL}/t1`).flush({ id: 't1', name: 'Acme' });
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const button = (label: string) =>
      [...el.querySelectorAll('button')].find((b) => b.textContent?.trim() === label);
    return { fixture, el, http, url, button };
  }

  it('offers only Restore for a deleted user and keeps the profile read-only', async () => {
    const { el, button } = await render({
      ...base,
      isDeleted: true,
      deletedAt: '2026-11-25T10:00:00Z',
    });

    expect(button('Restore')).toBeDefined();
    expect(button('Delete permanently')).toBeDefined();
    expect(button('Deactivate')).toBeUndefined();
    expect(button('Delete')).toBeUndefined();
    expect([...el.querySelectorAll('input')].every((i) => i.disabled)).toBe(true);
  });

  it("shows the API's last-supervisor refusal and leaves the user as they were", async () => {
    const { fixture, el, http, url, button } = await render(base);

    button('Deactivate')!.click();
    await fixture.whenStable();
    http
      .expectOne(`${url}/deactivate`)
      .flush({ code: 'user.last_supervisor' }, { status: 409, statusText: 'Conflict' });
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.querySelector('[role=alert]')?.textContent).toContain(
        "This is the organization's only active supervisor.",
      );
    });
    expect(el.textContent).toContain('Active');
  });

  it("on a Supervisor's own page uses api/users and offers no deactivate, delete or password reset", async () => {
    const { http, button } = await render(base, supervisor);

    expect(button('Set new password')).toBeUndefined();
    expect(button('Deactivate')).toBeUndefined();
    expect(button('Delete')).toBeUndefined();
    http.verify(); // no Control Panel request (the tenant is not fetched)
  });

  it('sends a Supervisor back to the list after deleting someone', async () => {
    const { fixture, http, url, button } = await render({ ...base, id: 'u2' }, supervisor);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);

    button('Delete')!.click();
    await fixture.whenStable();
    http.expectOne(url).flush({ ...base, id: 'u2', isDeleted: true });
    await vi.waitFor(() => expect(navigate).toHaveBeenCalledWith('/users'));
  });
});
