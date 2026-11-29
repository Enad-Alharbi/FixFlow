import { httpResource } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  IconAlertTriangle,
  IconCategory,
  IconEyeOff,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { ApiErrors } from '../../core/http/api-error';
import { Button } from '../../shared/ui/button/button';
import { EmptyState } from '../../shared/ui/empty-state/empty-state';
import { StateBadge } from '../../shared/ui/state-badge/state-badge';
import { Toasts } from '../../shared/ui/toast/toast';
import { NameForm } from './name-form';
import { ReferenceActions } from './reference-actions';
import { CategoryItem, MANAGE_PARAMS, ReferenceApi, referenceUrl } from './reference.api';

/**
 * Supervisor: the organization's categories (CLAUDE.md §17, Phase 6). Add at the top, rename in place,
 * deactivate what's no longer used (old requests keep it), delete only mistakes.
 */
@Component({
  selector: 'app-categories-page',
  imports: [TranslocoDirective, TablerIconComponent, Button, EmptyState, StateBadge, NameForm],
  providers: [ReferenceActions],
  templateUrl: './categories-page.html',
  styleUrl: './reference-page.scss',
})
export class CategoriesPage {
  private readonly api = inject(ReferenceApi);
  private readonly toasts = inject(Toasts);
  protected readonly actions = inject(ReferenceActions);
  protected readonly apiErrors = inject(ApiErrors);

  protected readonly categories = httpResource<CategoryItem[]>(() => ({
    url: referenceUrl('categories'),
    params: MANAGE_PARAMS,
  }));
  /** The row being renamed. */
  protected readonly editing = signal<string | null>(null);
  protected readonly icons = { empty: IconCategory, off: IconEyeOff, alert: IconAlertTriangle };
  protected readonly reload = () => this.categories.reload();

  protected readonly add = async (name: string) => {
    await this.api.create('categories', name);
    this.toasts.show('reference.added', { name });
    this.reload();
  };

  protected rename(item: CategoryItem) {
    return async (name: string) => {
      await this.api.rename('categories', item.id, name);
      this.toasts.show('reference.saved');
      this.editing.set(null);
      this.reload();
    };
  }
}
