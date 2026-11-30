import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  IconAlertTriangle,
  IconDownload,
  IconFileTypePdf,
  IconPaperclip,
  IconPhoto,
  IconTrash,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { serverFieldCodes } from '../../core/forms/coded';
import { ApiErrors } from '../../core/http/api-error';
import { LanguageService } from '../../core/i18n/language.service';
import { LocalDatePipe } from '../../core/i18n/local-date.pipe';
import { Button } from '../../shared/ui/button/button';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { AttachmentItem, REQUESTS_URL, RequestDetails, RequestsApi } from './requests.api';

// D31. The API checks again (by content); these only give quick feedback before uploading.
const MAX_SIZE = 10 * 1024 * 1024;
const MAX_FILES = 10;
const ACCEPT = '.jpg,.jpeg,.png,.webp,.pdf,image/jpeg,image/png,image/webp,application/pdf';
const ALLOWED_TYPES = ['image/jpeg', 'image/png', 'image/webp', 'application/pdf'];

/**
 * Files on the request (D31): photos of the problem, evidence of the work, PDFs. Upload follows the request's
 * "comment" action; on a phone the picker also offers the camera. Several files go up one after another.
 */
@Component({
  selector: 'app-attachments-panel',
  imports: [TranslocoDirective, TablerIconComponent, LocalDatePipe, Button],
  template: `
    <ng-container *transloco="let t">
      <div class="title">
        <h2 id="attachments-heading">{{ t('requests.attachments.title') }}</h2>
        @if (files.hasValue()) {
          <span class="count">{{
            t('requests.attachments.count', { count: files.value().length, max: maxFiles })
          }}</span>
        }
      </div>

      @if (files.error(); as loadError) {
        <p class="alert" role="alert">
          <tabler-icon [icon]="icons.alert" aria-hidden="true" />{{ t(apiErrors.key(loadError)) }}
        </p>
      } @else if (files.hasValue()) {
        @if (files.value().length === 0) {
          <p class="muted">{{ t('requests.attachments.empty') }}</p>
        } @else {
          <ul class="files">
            @for (f of files.value(); track f.id) {
              <li>
                <tabler-icon
                  class="kind"
                  [icon]="f.contentType === 'application/pdf' ? icons.pdf : icons.image"
                  aria-hidden="true"
                />
                <span class="info">
                  <bdi class="name">{{ f.fileName }}</bdi>
                  <span class="meta">
                    <span class="num">{{ size(f.size) }}</span> ·
                    <bdi>{{ f.uploadedBy.displayName ?? t('requests.removedPerson') }}</bdi> ·
                    <span class="num">{{ f.createdAt | localDate }}</span>
                  </span>
                </span>
                <span class="row-actions">
                  <button
                    appButton
                    variant="ghost"
                    type="button"
                    [attr.aria-label]="t('requests.attachments.download', { name: f.fileName })"
                    [loading]="busy() === f.id"
                    (click)="download(f)"
                  >
                    <tabler-icon [icon]="icons.download" aria-hidden="true" />
                  </button>
                  @if (f.canDelete) {
                    <button
                      appButton
                      variant="ghost"
                      type="button"
                      [attr.aria-label]="t('requests.attachments.delete', { name: f.fileName })"
                      (click)="remove(f)"
                    >
                      <tabler-icon [icon]="icons.delete" aria-hidden="true" />
                    </button>
                  }
                </span>
              </li>
            }
          </ul>
        }
      } @else {
        <p class="muted" aria-busy="true">{{ t('common.loading') }}</p>
      }

      <div role="alert">
        @if (problem(); as p) {
          <p class="alert">
            <tabler-icon [icon]="icons.alert" aria-hidden="true" />
            <!-- One text run: the alert lays its children out as separate items. -->
            <span>
              @if (p.name) {
                <bdi>{{ p.name }}</bdi>:
              }
              {{ t(p.key) }}
            </span>
          </p>
        }
      </div>

      @if (canUpload()) {
        <div class="upload">
          <!-- The native picker, behind a styled button: keyboard, screen readers and the phone camera all work. -->
          <input
            #picker
            id="attachment-picker"
            class="visually-hidden"
            type="file"
            multiple
            [accept]="accept"
            (change)="upload(picker)"
          />
          <button
            appButton
            type="button"
            [loading]="uploading()"
            [disabled]="full()"
            (click)="picker.click()"
          >
            <tabler-icon [icon]="icons.add" aria-hidden="true" />{{ t('requests.attachments.add') }}
          </button>
          <span class="hint">{{ t('requests.attachments.hint') }}</span>
        </div>
      }
    </ng-container>
  `,
  styles: `
    :host {
      display: grid;
      gap: var(--space-3);
    }

    .title {
      display: flex;
      flex-wrap: wrap;
      align-items: baseline;
      justify-content: space-between;
      gap: var(--space-2);

      h2 {
        font-size: var(--fs-xl);
      }
    }

    .count,
    .meta,
    .hint {
      color: var(--color-text-muted);
      font-size: var(--fs-sm);
    }

    .muted {
      margin: 0;
      color: var(--color-text-muted);
    }

    .files {
      display: grid;
      margin: 0;
      padding: 0;
      list-style: none;

      li {
        display: flex;
        align-items: center;
        gap: var(--space-3);
        padding-block: var(--space-2);
        border-block-end: var(--border-width) solid var(--color-border-soft);
      }
    }

    .kind {
      flex: none;
      color: var(--color-text-muted);
      font-size: var(--fs-xl);
    }

    .info {
      display: grid;
      flex: 1;
      min-inline-size: 0;
    }

    .name {
      overflow: hidden;
      font-weight: var(--fw-semibold);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .num {
      font-family: var(--font-numeric);
      font-variant-numeric: tabular-nums;
    }

    .row-actions {
      display: flex;
      flex: none;
    }

    .upload {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--space-2) var(--space-3);
    }
  `,
  host: { class: 'panel', role: 'region', 'aria-labelledby': 'attachments-heading' },
})
export class AttachmentsPanel {
  private readonly api = inject(RequestsApi);
  private readonly confirm = inject(Confirm);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  protected readonly apiErrors = inject(ApiErrors);

  readonly request = input.required<RequestDetails>();

  // By id only, like the conversation: a status move must not refetch the list.
  private readonly requestId = computed(() => this.request().id);
  protected readonly files = httpResource<AttachmentItem[]>(
    () => `${REQUESTS_URL}/${this.requestId()}/attachments`,
  );
  protected readonly canUpload = computed(() => this.request().actions.includes('comment'));
  protected readonly full = computed(() => (this.files.value()?.length ?? 0) >= MAX_FILES);
  protected readonly uploading = signal(false);
  protected readonly busy = signal<string | null>(null);
  /** The last problem, with the file it was about when there is one. */
  protected readonly problem = signal<{ key: string; name?: string } | null>(null);
  protected readonly maxFiles = MAX_FILES;
  protected readonly accept = ACCEPT;
  protected readonly icons = {
    alert: IconAlertTriangle,
    add: IconPaperclip,
    download: IconDownload,
    delete: IconTrash,
    pdf: IconFileTypePdf,
    image: IconPhoto,
  };

  protected size(bytes: number): string {
    const mb = bytes >= 1024 * 1024;
    return new Intl.NumberFormat(this.language.locale(), {
      style: 'unit',
      unit: mb ? 'megabyte' : 'kilobyte',
      maximumFractionDigits: 1,
    }).format(mb ? bytes / 1024 / 1024 : Math.max(bytes / 1024, 0.1));
  }

  protected async upload(picker: HTMLInputElement): Promise<void> {
    const chosen = [...(picker.files ?? [])];
    picker.value = ''; // picking the same file again still fires change
    this.problem.set(null);
    this.uploading.set(true);
    try {
      for (const file of chosen) {
        const local = this.check(file);
        if (local) {
          this.problem.set({ key: local, name: file.name });
          break;
        }
        try {
          const added = await this.api.uploadAttachment(this.request().id, file);
          this.files.update((list) => [...(list ?? []), added]);
        } catch (error) {
          // A refused file comes back as a "file" field error (type, size); anything else is the request itself.
          const code = serverFieldCodes(error)['file'];
          const key = code ? this.apiErrors.codeKey(code) : this.apiErrors.key(error);
          this.problem.set({ key, name: file.name });
          break;
        }
      }
    } finally {
      this.uploading.set(false);
    }
  }

  protected async download(file: AttachmentItem): Promise<void> {
    this.busy.set(file.id);
    this.problem.set(null);
    try {
      const blob = await this.api.downloadAttachment(this.request().id, file.id);
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = file.fileName;
      link.click();
      URL.revokeObjectURL(url);
    } catch (error) {
      this.problem.set({ key: this.apiErrors.key(error), name: file.fileName });
    } finally {
      this.busy.set(null);
    }
  }

  protected async remove(file: AttachmentItem): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.transloco.translate('requests.attachments.deleteConfirm.title', {
        name: file.fileName,
      }),
      message: this.transloco.translate('requests.attachments.deleteConfirm.message'),
      confirm: this.transloco.translate('requests.attachments.deleteButton'),
      danger: true,
    });
    if (!ok) return;

    this.problem.set(null);
    try {
      await this.api.deleteAttachment(this.request().id, file.id);
      this.files.update((list) => list?.filter((f) => f.id !== file.id));
    } catch (error) {
      this.problem.set({ key: this.apiErrors.key(error), name: file.fileName });
    }
  }

  /** Quick checks before sending; null when the file may go up. */
  private check(file: File): string | null {
    if ((this.files.value()?.length ?? 0) >= MAX_FILES) return 'errors.attachment.limit_reached';
    if (file.size === 0) return 'errors.attachment.empty';
    if (file.size > MAX_SIZE) return 'errors.attachment.too_large';
    if (file.type && !ALLOWED_TYPES.includes(file.type)) return 'errors.attachment.type_invalid';
    return null;
  }
}
