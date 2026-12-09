import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  IconAlertTriangle,
  IconFileTypePdf,
  IconLock,
  IconPaperclip,
  IconPhoto,
  IconSend,
  IconTrash,
  IconX,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { AuthService } from '../../core/auth/auth.service';
import { serverFieldCodes } from '../../core/forms/coded';
import { ApiErrors } from '../../core/http/api-error';
import { LanguageService } from '../../core/i18n/language.service';
import { LocalDatePipe } from '../../core/i18n/local-date.pipe';
import { Button } from '../../shared/ui/button/button';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { MessageFiles, fileSize, isPdf } from './message-files';
import { CommentItem, REQUESTS_URL, RequestDetails, RequestsApi } from './requests.api';

const BODY_MAX = 2000; // RequestComment.BodyMaxLength
// D31. The API checks again (by content); these only give quick feedback before sending.
const MAX_SIZE = 10 * 1024 * 1024;
const MAX_FILES = 10;
const ACCEPT = '.jpg,.jpeg,.png,.webp,.pdf,image/jpeg,image/png,image/webp,application/pdf';
const ALLOWED_TYPES = ['image/jpeg', 'image/png', 'image/webp', 'application/pdf'];

/**
 * The request's conversation (D30): oldest first, so it reads top to bottom. A message is text, photos/files, or
 * both (D32). Internal comments (D12) are marked with a lock and a canary edge; the API never sends them, or their
 * files, to a Requester. Writing needs the request's "comment" action.
 */
@Component({
  selector: 'app-conversation',
  imports: [
    ReactiveFormsModule,
    TranslocoDirective,
    TablerIconComponent,
    LocalDatePipe,
    Button,
    Field,
    FieldInput,
    MessageFiles,
  ],
  template: `
    <ng-container *transloco="let t">
      <h2 id="conversation-heading">{{ t('requests.comments.title') }}</h2>
      @if (comments.error(); as loadError) {
        <p class="alert" role="alert">
          <tabler-icon [icon]="icons.alert" aria-hidden="true" />{{ t(apiErrors.key(loadError)) }}
        </p>
      } @else if (comments.hasValue()) {
        @if (comments.value().length === 0) {
          <p class="muted">{{ t('requests.comments.empty') }}</p>
        } @else {
          <ol class="comments">
            @for (c of comments.value(); track c.id) {
              <li [class.internal]="c.isInternal">
                <div class="head">
                  <bdi class="author">{{
                    c.author.displayName ?? t('requests.removedPerson')
                  }}</bdi>
                  @if (c.isInternal) {
                    <span class="flag">
                      <tabler-icon [icon]="icons.internal" aria-hidden="true" />{{
                        t('requests.comments.internal')
                      }}
                    </span>
                  }
                  <span class="date">{{ c.createdAt | localDate }}</span>
                  @if (c.canDelete) {
                    <button
                      appButton
                      variant="ghost"
                      type="button"
                      class="delete"
                      [attr.aria-label]="t('requests.comments.delete')"
                      [loading]="deleting() === c.id"
                      (click)="remove(c)"
                    >
                      <tabler-icon [icon]="icons.delete" aria-hidden="true" />
                    </button>
                  }
                </div>
                @if (c.deleted) {
                  <p class="body muted">{{ t('requests.comments.deleted') }}</p>
                } @else {
                  @if (c.body) {
                    <p class="body" dir="auto">{{ c.body }}</p>
                  }
                  @if (c.attachments.length) {
                    <app-message-files [requestId]="request().id" [files]="c.attachments" />
                  }
                }
              </li>
            }
          </ol>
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
      @if (canWrite()) {
        <form class="compose" (submit)="send($event)" novalidate>
          <app-field [label]="t('requests.comments.label')" [error]="bodyError(t)">
            <textarea
              appInput
              rows="3"
              dir="auto"
              [maxLength]="bodyMax"
              [formControl]="body"
            ></textarea>
          </app-field>

          @if (chosen().length) {
            <ul class="chosen" [attr.aria-label]="t('requests.attachments.chosen')">
              @for (f of chosen(); track $index) {
                <li>
                  <tabler-icon
                    class="kind"
                    [icon]="isPdf(f) ? icons.pdf : icons.image"
                    aria-hidden="true"
                  />
                  <bdi class="name">{{ f.name }}</bdi>
                  <span class="size">{{ size(f.size) }}</span>
                  <button
                    appButton
                    variant="ghost"
                    type="button"
                    [attr.aria-label]="t('requests.attachments.remove', { name: f.name })"
                    (click)="unpick($index)"
                  >
                    <tabler-icon [icon]="icons.remove" aria-hidden="true" />
                  </button>
                </li>
              }
            </ul>
          }

          <div class="attach">
            <!-- The native picker, behind a styled button: keyboard, screen readers and the phone camera all work. -->
            <input
              #picker
              class="visually-hidden"
              type="file"
              multiple
              tabindex="-1"
              [accept]="accept"
              (change)="pick(picker)"
            />
            <button appButton type="button" [disabled]="full()" (click)="picker.click()">
              <tabler-icon [icon]="icons.attach" aria-hidden="true" />{{
                t('requests.attachments.add')
              }}
            </button>
            <span class="hint">{{ t('requests.attachments.hint') }}</span>
          </div>

          @if (mayMarkInternal()) {
            <label class="check">
              <input type="checkbox" [formControl]="internal" />
              <span>
                {{ t('requests.comments.markInternal') }}
                <span class="check-hint">{{ t('requests.comments.internalHint') }}</span>
              </span>
            </label>
          }
          <div>
            <button appButton variant="primary" type="submit" [loading]="sending()">
              <tabler-icon [icon]="icons.send" aria-hidden="true" />{{
                t('requests.comments.send')
              }}
            </button>
          </div>
        </form>
      } @else {
        <p class="muted">{{ t('requests.comments.readOnly') }}</p>
      }
    </ng-container>
  `,
  styles: `
    :host,
    .compose {
      display: grid;
      gap: var(--space-3);
    }

    h2 {
      font-size: var(--fs-xl);
    }

    .muted {
      margin: 0;
      color: var(--color-text-muted);
    }

    .comments {
      display: grid;
      gap: var(--space-3);
      margin: 0;
      padding: 0;
      list-style: none;

      li {
        display: grid;
        gap: var(--space-2);
        padding: var(--space-2) var(--space-3);
        border-inline-start: var(--space-1) solid var(--color-border);
      }

      // Internal: a canary edge on paper, plus the lock and the word, so colour is never the only signal.
      .internal {
        border-inline-start-color: var(--color-highlight);
        background: var(--color-page);
      }
    }

    .head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--space-1) var(--space-3);
    }

    .author {
      font-weight: var(--fw-semibold);
    }

    .flag {
      display: inline-flex;
      align-items: center;
      gap: var(--space-1);
      font-size: var(--fs-sm);
      font-weight: var(--fw-semibold);
    }

    .date,
    .size {
      color: var(--color-text-muted);
      font-family: var(--font-numeric);
      font-size: var(--fs-sm);
      font-variant-numeric: tabular-nums;
    }

    .delete {
      margin-inline-start: auto;
    }

    .body {
      margin: 0;
      max-inline-size: 68ch;
      white-space: pre-line;
      overflow-wrap: anywhere;
    }

    .chosen {
      display: grid;
      margin: 0;
      padding: 0;
      list-style: none;

      li {
        display: flex;
        align-items: center;
        gap: var(--space-2);
      }
    }

    .kind {
      flex: none;
      color: var(--color-text-muted);
    }

    .name {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .attach {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--space-2) var(--space-3);
    }

    .hint {
      color: var(--color-text-muted);
      font-size: var(--fs-sm);
    }

    .check {
      display: flex;
      align-items: flex-start;
      gap: var(--space-3);
      cursor: pointer;

      input {
        inline-size: var(--space-5);
        block-size: var(--space-5);
        margin: 0;
        accent-color: var(--color-accent);
      }
    }

    .check-hint {
      display: block;
      color: var(--color-text-muted);
      font-size: var(--fs-sm);
    }
  `,
  host: { class: 'panel', role: 'region', 'aria-labelledby': 'conversation-heading' },
})
export class Conversation {
  private readonly api = inject(RequestsApi);
  private readonly auth = inject(AuthService);
  private readonly confirm = inject(Confirm);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  protected readonly apiErrors = inject(ApiErrors);

  readonly request = input.required<RequestDetails>();

  // Keyed by the id alone (a computed string only notifies when it changes): a status move hands the page a new
  // request object, which must not refetch the conversation.
  private readonly requestId = computed(() => this.request().id);
  protected readonly comments = httpResource<CommentItem[]>(
    () => `${REQUESTS_URL}/${this.requestId()}/comments`,
  );
  protected readonly canWrite = computed(() => this.request().actions.includes('comment'));
  protected readonly mayMarkInternal = computed(() => this.auth.user()?.role !== 'Requester');
  protected readonly body = new FormControl('', { nonNullable: true });
  protected readonly internal = new FormControl(false, { nonNullable: true });
  /** Files picked for the next message. */
  protected readonly chosen = signal<File[]>([]);
  // Files the requester can't see still count towards the limit, so the server may refuse a little sooner.
  private readonly fileCount = computed(
    () => (this.comments.value() ?? []).reduce((n, c) => n + c.attachments.length, 0) + this.chosen().length,
  );
  protected readonly full = computed(() => this.fileCount() >= MAX_FILES);
  protected readonly sending = signal(false);
  protected readonly deleting = signal<string | null>(null);
  private readonly error = signal<unknown>(null);
  /** A file refused here, before sending, with its name. */
  private readonly localProblem = signal<{ key: string; name: string } | null>(null);
  private readonly submitted = signal(false);
  protected readonly bodyMax = BODY_MAX;
  protected readonly accept = ACCEPT;
  protected readonly isPdf = isPdf;
  protected readonly icons = {
    alert: IconAlertTriangle,
    internal: IconLock,
    send: IconSend,
    delete: IconTrash,
    attach: IconPaperclip,
    remove: IconX,
    pdf: IconFileTypePdf,
    image: IconPhoto,
  };

  constructor() {
    this.body.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.error.set(null));
  }

  protected size(bytes: number): string {
    return fileSize(bytes, this.language.locale());
  }

  protected bodyError(t: (key: string) => string): string | null {
    const code =
      serverFieldCodes(this.error())['body'] ??
      (this.submitted() && !this.body.value.trim() && !this.chosen().length
        ? 'comment.body_invalid'
        : null);
    return code ? t(this.apiErrors.codeKey(code)) : null;
  }

  /** The alert above the form: a file refused here, a file refused by the server, or anything else. */
  protected problem(): { key: string; name?: string } | null {
    const local = this.localProblem();
    if (local) return local;
    const error = this.error();
    if (!error) return null;
    const codes = serverFieldCodes(error);
    if (codes['files']) return { key: this.apiErrors.codeKey(codes['files']) };
    return codes['body'] ? null : { key: this.apiErrors.key(error) };
  }

  protected pick(picker: HTMLInputElement): void {
    const picked = [...(picker.files ?? [])];
    picker.value = ''; // picking the same file again still fires change
    this.localProblem.set(null);
    this.error.set(null);
    for (const file of picked) {
      const key = this.check(file);
      if (key) {
        this.localProblem.set({ key, name: file.name });
        break;
      }
      this.chosen.update((list) => [...list, file]);
    }
  }

  protected unpick(index: number): void {
    this.chosen.update((list) => list.filter((_, i) => i !== index));
    this.localProblem.set(null);
  }

  protected async send(event: Event): Promise<void> {
    event.preventDefault();
    this.submitted.set(true);
    this.error.set(null);
    this.localProblem.set(null);
    const body = this.body.value.trim();
    const files = this.chosen();
    if ((!body && !files.length) || this.sending()) return;

    this.sending.set(true);
    try {
      const created = await this.api.comment(this.request().id, body, this.internal.value, files);
      this.comments.update((list) => [...(list ?? []), created]);
      this.body.reset('');
      this.internal.reset(false);
      this.chosen.set([]);
      this.submitted.set(false);
    } catch (error) {
      this.error.set(error);
    } finally {
      this.sending.set(false);
    }
  }

  protected async remove(comment: CommentItem): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.transloco.translate('requests.comments.deleteConfirm.title'),
      message: this.transloco.translate('requests.comments.deleteConfirm.message'),
      confirm: this.transloco.translate('requests.comments.delete'),
      danger: true,
    });
    if (!ok) return;

    this.deleting.set(comment.id);
    this.error.set(null);
    try {
      await this.api.deleteComment(this.request().id, comment.id);
      this.comments.update((list) =>
        list?.map((c) =>
          c.id === comment.id
            ? { ...c, body: null, deleted: true, canDelete: false, attachments: [] }
            : c,
        ),
      );
    } catch (error) {
      this.error.set(error);
    } finally {
      this.deleting.set(null);
    }
  }

  /** Quick checks before sending; null when the file may go. */
  private check(file: File): string | null {
    if (this.fileCount() >= MAX_FILES) return 'errors.attachment.limit_reached';
    if (file.size === 0) return 'errors.attachment.empty';
    if (file.size > MAX_SIZE) return 'errors.attachment.too_large';
    if (file.type && !ALLOWED_TYPES.includes(file.type)) return 'errors.attachment.type_invalid';
    return null;
  }
}
