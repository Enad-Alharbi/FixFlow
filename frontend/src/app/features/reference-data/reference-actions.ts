import { Injectable, inject, signal } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { ApiErrors } from '../../core/http/api-error';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { Toasts } from '../../shared/ui/toast/toast';
import { CategoryItem, ReferenceApi, ReferenceKind } from './reference.api';

/**
 * The row actions both pages share: deactivate/reactivate and delete (confirmed), each followed by a reload.
 * Provided per page, so each page has its own error message.
 */
@Injectable()
export class ReferenceActions {
  private readonly api = inject(ReferenceApi);
  private readonly confirm = inject(Confirm);
  private readonly toasts = inject(Toasts);
  private readonly transloco = inject(TranslocoService);
  private readonly apiErrors = inject(ApiErrors);

  /** Translation key of the last failure (e.g. location.has_children), or null. */
  readonly errorKey = signal<string | null>(null);
  readonly busy = signal<string | null>(null);

  setActive(kind: ReferenceKind, item: CategoryItem, active: boolean, reload: () => void) {
    return this.run(
      item,
      reload,
      () => this.api.setActive(kind, item.id, active),
      `reference.${active ? 'reactivated' : 'deactivated'}`,
    );
  }

  async remove(kind: ReferenceKind, item: CategoryItem, reload: () => void): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.transloco.translate('reference.deleteConfirm.title', { name: item.name }),
      message: this.transloco.translate('reference.deleteConfirm.message'),
      confirm: this.transloco.translate('reference.delete'),
      danger: true,
    });
    if (ok) await this.run(item, reload, () => this.api.delete(kind, item.id), 'reference.deleted');
  }

  private async run(
    item: CategoryItem,
    reload: () => void,
    call: () => Promise<unknown>,
    doneKey: string,
  ) {
    if (this.busy()) return;
    this.busy.set(item.id);
    this.errorKey.set(null);
    try {
      await call();
      this.toasts.show(doneKey, { name: item.name });
    } catch (error) {
      this.errorKey.set(this.apiErrors.key(error));
    } finally {
      this.busy.set(null);
      reload(); // the list shows the stored state either way
    }
  }
}
