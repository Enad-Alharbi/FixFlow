import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Language } from '../i18n/language.service';
import { AUTH_URL, AuthService, CurrentUser } from './auth.service';

export const PROFILE_URL = `${environment.apiUrl}/api/profile`;

export interface ProfileUpdate {
  displayName: string;
  phone: string;
  preferredLanguage: Language | null;
}

export interface PasswordChange {
  currentPassword: string;
  newPassword: string;
  confirmPassword: string;
}

/** The signed-in user's own profile and password (Phase 5). Email and username are not editable here (D22). */
@Injectable({ providedIn: 'root' })
export class ProfileApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  async update(profile: ProfileUpdate): Promise<CurrentUser> {
    const me = await firstValueFrom(this.http.put<CurrentUser>(PROFILE_URL, profile));
    this.auth.setUser(me);
    return me;
  }

  /** The language switcher's choice, remembered for the signed-in user on every device. */
  async saveLanguage(language: Language): Promise<void> {
    const user = this.auth.user();
    if (!user || user.preferredLanguage === language) return;
    await this.update({
      displayName: user.displayName,
      phone: user.phone ?? '',
      preferredLanguage: language,
    });
  }

  /**
   * withCredentials: the refresh cookie (sent only to /api/auth) tells the API which session to keep; every other
   * session of this user is signed out.
   */
  changePassword(change: PasswordChange): Promise<void> {
    return firstValueFrom(
      this.http.post<void>(`${AUTH_URL}/password`, change, { withCredentials: true }),
    );
  }
}
