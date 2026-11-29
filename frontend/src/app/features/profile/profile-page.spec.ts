import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AUTH_URL, AuthService, CurrentUser } from '../../core/auth/auth.service';
import { PROFILE_URL } from '../../core/auth/profile.api';
import { LanguageService } from '../../core/i18n/language.service';
import { provideTestTranslations } from '../../core/i18n/testing';
import { ProfilePage } from './profile-page';

const me: CurrentUser = {
  id: 'u1',
  userName: 'sara',
  email: 'sara@example.com',
  displayName: 'Sara',
  phone: null,
  preferredLanguage: null,
  role: 'Technician',
  tenant: { id: 't1', name: 'Acme', code: 'acme', defaultLanguage: 'en', timeZone: 'Asia/Riyadh' },
};

describe('ProfilePage', () => {
  async function render() {
    const user = signal<CurrentUser | null>(me);
    const use = vi.fn().mockResolvedValue(undefined);
    TestBed.configureTestingModule({
      imports: [ProfilePage],
      providers: [
        provideTestTranslations(),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { user, setUser: (u: CurrentUser) => user.set(u) } },
        { provide: LanguageService, useValue: { language: signal('en'), use } },
      ],
    });
    const fixture = TestBed.createComponent(ProfilePage);
    fixture.detectChanges();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const http = TestBed.inject(HttpTestingController);
    const input = (label: string) =>
      [...el.querySelectorAll('app-field')]
        .find((f) => f.querySelector('label')?.textContent?.trim() === label)!
        .querySelector('input, select') as HTMLInputElement | HTMLSelectElement;
    const type = (label: string, value: string) => {
      const control = input(label);
      control.value = value;
      control.dispatchEvent(new Event(control instanceof HTMLSelectElement ? 'change' : 'input'));
      control.dispatchEvent(new Event('blur'));
    };
    const submit = (heading: string) =>
      [...el.querySelectorAll('form')]
        .find((f) => f.querySelector('h2')?.textContent?.trim() === heading)!
        .dispatchEvent(new Event('submit'));
    return { fixture, el, http, use, type, input, submit };
  }

  it('saves the profile and switches to the chosen language', async () => {
    const { fixture, http, use, type, submit } = await render();

    type('Language', 'ar');
    submit('Your details');
    http
      .expectOne((r) => r.method === 'PUT' && r.url === PROFILE_URL)
      .flush({ ...me, preferredLanguage: 'ar' });
    await fixture.whenStable();

    expect(use).toHaveBeenCalledWith('ar');
  });

  it('checks the password form while typing and sends nothing until it is right', async () => {
    const { fixture, el, http, type, submit } = await render();

    type('Current password', 'Old#Pass12');
    type('New password', 'New#Pass34');
    type('Confirm new password', 'New#Pass35');
    submit('Change password');
    fixture.detectChanges();

    expect(el.textContent).toContain("The passwords don't match.");
    http.expectNone(`${AUTH_URL}/password`);
  });

  it("shows the API's wrong-current-password answer under that field and clears it", async () => {
    const { fixture, el, http, type, input, submit } = await render();

    type('Current password', 'Wrong#Pass1');
    type('New password', 'New#Pass34');
    type('Confirm new password', 'New#Pass34');
    submit('Change password');
    http.expectOne(`${AUTH_URL}/password`).flush(
      {
        code: 'validation.failed',
        errors: { currentPassword: ['user.current_password_incorrect'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.textContent).toContain('The current password is incorrect.');
    });
    expect(input('Current password').value).toBe('');
  });
});
