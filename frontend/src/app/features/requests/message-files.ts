import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { Component, DestroyRef, OnInit, inject, input, signal } from '@angular/core';
import { DomSanitizer } from '@angular/platform-browser';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  IconDownload,
  IconFileTypePdf,
  IconX,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { LanguageService } from '../../core/i18n/language.service';
import { Button } from '../../shared/ui/button/button';
import { dialogOptions } from '../../shared/ui/dialog/dialog';
import { AttachmentItem, RequestsApi } from './requests.api';

export const isPdf = (f: { contentType: string } | { type: string }) =>
  ('contentType' in f ? f.contentType : f.type) === 'application/pdf';

/** "1.2 MB" / "340 kB" in the page's language. */
export function fileSize(bytes: number, locale: string): string {
  const mb = bytes >= 1024 * 1024;
  return new Intl.NumberFormat(locale, {
    style: 'unit',
    unit: mb ? 'megabyte' : 'kilobyte',
    maximumFractionDigits: 1,
  }).format(mb ? bytes / 1024 / 1024 : Math.max(bytes / 1024, 0.1));
}

/** Saves a Blob under the given name through a temporary link. */
export function saveBlob(blob: Blob, name: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
  URL.revokeObjectURL(url);
}

interface PreviewData {
  file: AttachmentItem;
  /** An object URL of the downloaded file; never the API address, which needs the token. */
  url: string;
  download: () => void;
}

/** One file, large: the photo itself or the PDF in the browser's own viewer. */
@Component({
  selector: 'app-file-preview',
  imports: [TranslocoDirective, TablerIconComponent, Button],
  template: `
    <ng-container *transloco="let t">
      <div class="bar">
        <bdi class="name">{{ data.file.fileName }}</bdi>
        <button appButton type="button" (click)="data.download()">
          <tabler-icon [icon]="icons.download" aria-hidden="true" />{{
            t('requests.attachments.downloadButton')
          }}
        </button>
        <button
          appButton
          variant="ghost"
          type="button"
          [attr.aria-label]="t('common.close')"
          (click)="ref.close()"
        >
          <tabler-icon [icon]="icons.close" aria-hidden="true" />
        </button>
      </div>
      @if (pdf) {
        <iframe class="view" [src]="pdfUrl" [title]="data.file.fileName"></iframe>
      } @else {
        <img class="view" [src]="data.url" [alt]="data.file.fileName" />
      }
    </ng-container>
  `,
  styles: `
    :host {
      display: grid;
      grid-template-rows: auto minmax(0, 1fr);
      grid-template-columns: minmax(0, 1fr); // else the iframe's default 300px width pushes past a phone screen
      gap: var(--space-3);
      inline-size: min(64rem, calc(100vi - var(--space-5)));
      block-size: calc(100dvb - var(--space-7));
      padding: var(--space-4);
      border-radius: var(--radius-lg);
      background: var(--color-surface);
      box-shadow: var(--shadow-overlay);
    }

    .bar {
      display: flex;
      align-items: center;
      gap: var(--space-3);
    }

    .name {
      flex: 1;
      min-inline-size: 0;
      overflow: hidden;
      font-weight: var(--fw-semibold);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .view {
      inline-size: 100%;
      block-size: 100%;
      border: 0;
      border-radius: var(--radius-md);
      background: var(--color-page);
      object-fit: contain;
    }
  `,
  host: { role: 'document' },
})
export class FilePreview {
  protected readonly data = inject<PreviewData>(DIALOG_DATA);
  protected readonly ref = inject(DialogRef);
  protected readonly pdf = isPdf(this.data.file);
  // An object URL we made from the API's bytes (type checked by content, D31), so it is safe to frame.
  protected readonly pdfUrl = inject(DomSanitizer).bypassSecurityTrustResourceUrl(this.data.url);
  protected readonly icons = { download: IconDownload, close: IconX };
}

/**
 * The files of one conversation message (D32): photos as thumbnails, PDFs as tiles. Any of them opens a preview,
 * with Download there too. Thumbnails are fetched with the token as Blobs and freed when the message leaves.
 */
@Component({
  selector: 'app-message-files',
  imports: [TranslocoDirective, TablerIconComponent],
  template: `
    <ul class="files" *transloco="let t">
      @for (f of files(); track f.id) {
        <li>
          <button
            type="button"
            class="tile"
            [class.doc]="isPdf(f)"
            [attr.aria-label]="t('requests.attachments.preview', { name: f.fileName })"
            [attr.aria-busy]="opening() === f.id"
            (click)="open(f)"
          >
            @if (isPdf(f)) {
              <tabler-icon class="kind" [icon]="icons.pdf" aria-hidden="true" />
              <bdi class="name">{{ f.fileName }}</bdi>
              <span class="size">{{ size(f.size) }}</span>
            } @else if (thumbs()[f.id]; as src) {
              <img [src]="src" alt="" />
            } @else {
              <span class="placeholder" aria-hidden="true"></span>
            }
          </button>
        </li>
      }
    </ul>
  `,
  styles: `
    .files {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .tile {
      display: grid;
      place-items: center;
      inline-size: var(--space-12);
      block-size: var(--space-12);
      overflow: hidden;
      padding: 0;
      border: var(--border-width) solid var(--color-border);
      border-radius: var(--radius-md);
      background: var(--color-page);
      cursor: zoom-in;

      img {
        inline-size: 100%;
        block-size: 100%;
        object-fit: cover;
      }
    }

    // A PDF tile grows with its name, up to a limit, so the name stays readable.
    .doc {
      align-content: center;
      gap: var(--space-1);
      inline-size: auto;
      min-inline-size: var(--space-12);
      max-inline-size: calc(var(--space-12) * 2.5);
      padding: var(--space-2) var(--space-3);
      color: var(--color-text);
      text-align: center;
    }

    .kind {
      color: var(--color-text-muted);
      font-size: var(--fs-xl);
    }

    .name {
      max-inline-size: 100%;
      overflow: hidden;
      font-size: var(--fs-sm);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .size {
      color: var(--color-text-muted);
      font-family: var(--font-numeric);
      font-size: var(--fs-sm);
    }
  `,
})
export class MessageFiles implements OnInit {
  private readonly api = inject(RequestsApi);
  private readonly dialog = inject(Dialog);
  private readonly language = inject(LanguageService);

  readonly requestId = input.required<string>();
  readonly files = input.required<AttachmentItem[]>();

  protected readonly thumbs = signal<Record<string, string>>({});
  protected readonly opening = signal<string | null>(null);
  protected readonly isPdf = isPdf;
  protected readonly icons = { pdf: IconFileTypePdf };
  private readonly blobs = new Map<string, Blob>();

  constructor() {
    inject(DestroyRef).onDestroy(() => Object.values(this.thumbs()).forEach(URL.revokeObjectURL));
  }

  ngOnInit(): void {
    for (const f of this.files().filter((f) => !isPdf(f))) {
      this.blob(f)
        .then((blob) => this.thumbs.update((t) => ({ ...t, [f.id]: URL.createObjectURL(blob) })))
        .catch(() => undefined); // the tile stays a placeholder; opening it tries again and shows nothing worse
    }
  }

  protected size(bytes: number): string {
    return fileSize(bytes, this.language.locale());
  }

  protected async open(file: AttachmentItem): Promise<void> {
    this.opening.set(file.id);
    try {
      const blob = await this.blob(file);
      const url = URL.createObjectURL(blob);
      const ref = this.dialog.open(
        FilePreview,
        dialogOptions<PreviewData>(file.fileName, {
          file,
          url,
          download: () => saveBlob(blob, file.fileName),
        }),
      );
      ref.closed.subscribe(() => URL.revokeObjectURL(url));
    } catch {
      // shortcut: a failed preview just doesn't open; add an inline error if files go missing in practice.
    } finally {
      this.opening.set(null);
    }
  }

  private async blob(file: AttachmentItem): Promise<Blob> {
    const known = this.blobs.get(file.id);
    if (known) return known;
    const blob = await this.api.downloadAttachment(this.requestId(), file.id);
    this.blobs.set(file.id, blob);
    return blob;
  }
}
