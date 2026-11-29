import { Dialog } from '@angular/cdk/dialog';
import { Component, computed, inject, viewChild } from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { IconUserPlus, TablerIconComponent } from '@tabler/icons-angular';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { Button } from '../../shared/ui/button/button';
import { dialogOptions } from '../../shared/ui/dialog/dialog';
import { Toasts } from '../../shared/ui/toast/toast';
import { CreateUserData, CreateUserDialog } from './user-dialogs';
import { UserTable } from './user-table';
import { UserDetails } from './users.api';

/**
 * Tenant app, Supervisor: the organization's users (CLAUDE.md §7.2). The same table and Create User modal as the
 * Control Panel; UsersApi sends everything to api/users, where the tenant comes from the token.
 */
@Component({
  selector: 'app-tenant-users-page',
  imports: [TranslocoDirective, TablerIconComponent, Button, UserTable],
  template: `
    <ng-container *transloco="let t">
      <header class="page-header">
        <h1>{{ t('users.title') }}</h1>
        <button appButton variant="primary" type="button" (click)="create()">
          <tabler-icon [icon]="addIcon" aria-hidden="true" />{{ t('users.new') }}
        </button>
      </header>
      <app-user-table [tenantId]="tenantId()" />
    </ng-container>
  `,
  styles: `
    :host {
      display: grid;
      gap: var(--space-5);
    }
  `,
})
export class TenantUsersPage {
  private readonly dialog = inject(Dialog);
  private readonly toasts = inject(Toasts);
  private readonly transloco = inject(TranslocoService);
  private readonly auth = inject(AuthService);

  protected readonly tenantId = computed(() => this.auth.user()?.tenant?.id ?? null);
  protected readonly addIcon = IconUserPlus;
  private readonly table = viewChild.required(UserTable);

  protected async create(): Promise<void> {
    const title = this.transloco.translate('users.new');
    const ref = this.dialog.open<UserDetails, CreateUserData>(
      CreateUserDialog,
      dialogOptions(title, { tenantId: undefined, title }),
    );
    const user = await firstValueFrom(ref.closed);
    if (!user) return;
    this.toasts.show('users.created', { name: user.displayName });
    this.table().reload();
  }
}
