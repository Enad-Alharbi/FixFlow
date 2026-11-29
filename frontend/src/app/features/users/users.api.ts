import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth/auth.service';
import { TenantRole } from './user-fields/user-fields';
import { NewUser, TENANTS_URL } from '../platform/tenants/tenants.api';

/** Mirrors Features/Users/UserContracts.cs. */
export interface UserDetails {
  id: string;
  tenantId: string;
  userName: string;
  email: string;
  displayName: string;
  phone: string | null;
  role: TenantRole;
  isActive: boolean;
  isDeleted: boolean;
  deletedAt: string | null;
  /** In the future = locked until then. */
  lockoutEnd: string | null;
  lastSignInAt: string | null;
}

export interface UserListItem extends Omit<UserDetails, 'phone'> {
  tenantName: string;
  tenantCode: string;
}

export type UserProfile = Pick<UserDetails, 'displayName' | 'userName' | 'email'> & {
  phone: string;
};

/** One state per account, in order of what matters most: deleted, then deactivated, then locked. */
export type AccountState = 'deleted' | 'deactivated' | 'locked' | 'active';
export function accountState(
  user: Pick<UserDetails, 'isDeleted' | 'isActive' | 'lockoutEnd'>,
): AccountState {
  if (user.isDeleted) return 'deleted';
  if (!user.isActive) return 'deactivated';
  if (user.lockoutEnd && new Date(user.lockoutEnd) > new Date()) return 'locked';
  return 'active';
}

export const PLATFORM_USERS_URL = `${environment.apiUrl}/api/platform/users`;
export const tenantUsersUrl = (tenantId: string) => `${TENANTS_URL}/${tenantId}/users`;
/** A Supervisor's own tenant: the API takes the tenant from the token, never from the URL (D20). */
export const OWN_TENANT_USERS_URL = `${environment.apiUrl}/api/users`;

type UserAction = 'deactivate' | 'reactivate' | 'unlock' | 'restore';

/**
 * The same screens serve both planes. The Platform Admin names the tenant in every URL (the API answers 404 for a
 * user of any other tenant); a Supervisor's calls go to api/users and the tenant argument is ignored.
 */
@Injectable({ providedIn: 'root' })
export class UsersApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  /** null tenant (Platform Admin only): every tenant's users. */
  collectionUrl(tenantId: string | undefined | null): string {
    if (!this.auth.isPlatformAdmin()) return OWN_TENANT_USERS_URL;
    return tenantId ? tenantUsersUrl(tenantId) : PLATFORM_USERS_URL;
  }

  itemUrl(tenantId: string | undefined, id: string): string {
    return `${this.collectionUrl(tenantId)}/${id}`;
  }

  /** The user's page in the current plane. */
  link(tenantId: string, id: string): string[] {
    return this.auth.isPlatformAdmin()
      ? ['/platform/tenants', tenantId, 'users', id]
      : ['/users', id];
  }

  create(tenantId: string | undefined, user: NewUser): Promise<UserDetails> {
    return firstValueFrom(this.http.post<UserDetails>(this.collectionUrl(tenantId), user));
  }

  update(tenantId: string | undefined, id: string, profile: UserProfile): Promise<UserDetails> {
    return firstValueFrom(this.http.put<UserDetails>(this.itemUrl(tenantId, id), profile));
  }

  changeRole(tenantId: string | undefined, id: string, role: TenantRole): Promise<UserDetails> {
    return firstValueFrom(
      this.http.post<UserDetails>(`${this.itemUrl(tenantId, id)}/role`, { role }),
    );
  }

  setPassword(tenantId: string | undefined, id: string, password: string): Promise<UserDetails> {
    return firstValueFrom(
      this.http.post<UserDetails>(`${this.itemUrl(tenantId, id)}/password`, { password }),
    );
  }

  act(tenantId: string | undefined, id: string, action: UserAction): Promise<UserDetails> {
    return firstValueFrom(
      this.http.post<UserDetails>(`${this.itemUrl(tenantId, id)}/${action}`, null),
    );
  }

  /** Permanent delete, Platform Admin only (ADR 0006): the admin types the username to confirm. */
  erase(tenantId: string, id: string, confirmUserName: string): Promise<void> {
    return firstValueFrom(
      this.http.post<void>(`${this.itemUrl(tenantId, id)}/erase`, { confirmUserName }),
    );
  }

  /** Soft delete. */
  delete(tenantId: string | undefined, id: string): Promise<UserDetails> {
    return firstValueFrom(this.http.delete<UserDetails>(this.itemUrl(tenantId, id)));
  }
}
