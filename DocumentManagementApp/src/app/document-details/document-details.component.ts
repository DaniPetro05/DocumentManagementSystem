import { Component, OnDestroy, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DocumentServiceService } from '../services/document-service.service';
import { Document } from '../document.model';

@Component({
  selector: 'app-document-details',
  standalone: true, //stated explicilty for directly putting in route configuration
  imports: [FormsModule],
  templateUrl: './document-details.component.html',
  styleUrl: './document-details.component.css'
})
export class DocumentDetailsComponent implements OnInit, OnDestroy {
  newDocument: Document = {
    id: 0,
    title: '',
    format: ''
  };

  selectedFile: File | null = null;
  inferredFormat: string = '';

  editingDocumentId: number | null = null;

  selectedDocument: Document | null = null;

  showConvertDialog: boolean = false;

  availableFormats(doc: Document): string[] {
    const map: Record<string, string[]> = {
      'pdf':  ['html'],
      'docx': ['pdf', 'odt', 'html', 'txt'],
      'odt':  ['pdf', 'docx', 'html', 'txt'],
      'html': ['pdf', 'docx', 'odt'],
      'txt':  ['pdf', 'docx', 'odt', 'html']
    };
    return map[doc.format?.toLowerCase()] ?? [];
  }

  message: string = '';
  errorMessage: string = '';

  private _timer: any;
  
  constructor(public DocumentService : DocumentServiceService) {}

  ngOnInit(): void {
    if (this.isDark()) document.documentElement.setAttribute('data-bs-theme', 'dark');
    console.log('DocumentDetailsComponent initialized');
    this.DocumentService.subscribeContent();

    this._timer = setInterval(() => {
      if (this.DocumentService.list.some(d => d.status === 'PENDING' || d.status === 'OCR_DONE')) {
        this.DocumentService.subscribeContent();
      }
    }, 5000);
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    if (input.files && input.files.length > 0) {
      this.selectedFile = input.files[0];
      this.inferredFormat = this.inferFormat(this.selectedFile);
    } else {
      this.selectedFile = null;
      this.inferredFormat = '';
    }
  }

  private inferFormat(file: File): string {
    //Benutzt die Dateiendung im Uppercase
    const ext = file.name.split('.').pop()?.toUpperCase() ?? '';
    return ext;
  }

  createDocument(): void {
    this.message = '';
    this.errorMessage = '';

    if (!this.newDocument.title.trim()) {
      this.errorMessage = 'Please enter a document title.';
      return;
    }

    if (this.editingDocumentId !== null) {
      this.updateDocument();
      return;
    }

    if (!this.selectedFile) {
      this.errorMessage = 'Please select a file to upload.';
      return;
    }

    this.DocumentService.createDocumentWithFile(
      this.newDocument.title,
      this.inferredFormat,
      this.selectedFile
    ).subscribe({
      next: createdDocument => {
        this.message = 'Document created successfully!';
        this.DocumentService.list.push(createdDocument);
        this.resetForm();
      },
      error: err => {
        console.error('Error creating document:', err);
        this.errorMessage = 'Could not create the document.';
      }
    });
  }

  editDocument(document: Document): void {
    this.message = '';
    this.errorMessage = '';

    this.editingDocumentId = document.id;
    this.newDocument = { ...document };
  }

  updateDocument(): void {
    const id = this.editingDocumentId;

    if (id === null) {
      return;
    }

    const updatedDocument: Document = {
      ...this.newDocument,
      id
    };

    this.DocumentService.updateDocument(updatedDocument).subscribe({
      next: () => {
        const index = this.DocumentService.list.findIndex(
          doc => doc.id === id
        );

        if (index !== -1) {
          this.DocumentService.list[index] = updatedDocument;
        }

        this.message = 'Document updated successfully!';
        this.resetForm();
      },
      error: err => {
        console.error('Error updating document:', err);
        this.errorMessage = 'Could not update the document.';
      }
    });
  }

  deleteDocument(document: Document): void {
    this.message = '';
    this.errorMessage = '';

    const confirmed = confirm(
      `Are you sure you want to delete "${document.title}"?`
    );

    if (!confirmed) {
      return;
    }

    this.DocumentService.deleteDocument(document.id).subscribe({
      next: () => {
        this.DocumentService.list =
          this.DocumentService.list.filter(
            doc => doc.id !== document.id
          );

        if (this.editingDocumentId === document.id) {
          this.resetForm();
        }

        this.message = 'Document deleted successfully!';
      },
      error: err => {
        console.error('Error deleting document:', err);
        this.errorMessage = 'Could not delete the document.';
      }
    });
  }

  convertDocument(document: Document): void {
    this.selectedDocument = document;
    this.showConvertDialog = true;
  }

  convertTo(targetFormat: string): void {
    if (!this.selectedDocument) return;
    const id = this.selectedDocument.id;

    this.DocumentService.convertDocument(id, targetFormat).subscribe({
      next: () => {
        this.message = `Conversion to ${targetFormat} started!`;
        this.showConvertDialog = false;
        setTimeout(() => {
          this.DocumentService.subscribeContent();
          this.selectedDocument = this.DocumentService.list.find(d => d.id === id) ?? null;
        }, 5000);
      },
      error: err => {
        console.error(err);
        this.errorMessage = 'Conversion failed.';
      }
    });
  }

  downloadConverted(document: Document, format: string): void {
    this.DocumentService.downloadConverted(document.id, format)
      .subscribe(blob => {
        const url = URL.createObjectURL(blob);
        const a = window.document.createElement('a');
        a.href = url;
        a.download = `${document.title}.${format}`;
        a.click();
        URL.revokeObjectURL(url);
      });
  }

  downloadOriginal(document: Document): void {
    this.DocumentService.downloadOriginal(document.id)
      .subscribe(blob => {
        const url = URL.createObjectURL(blob);
        const a = window.document.createElement('a');
        a.href = url;
        a.download = `${document.title}.${document.format.toLowerCase()}`;
        a.click();
        URL.revokeObjectURL(url);
      });
  }

  getFormats(doc: Document): string {
    if (!doc.convertedDocuments || doc.convertedDocuments.length === 0)
      return doc.format;
    return doc.format + ', ' + doc.convertedDocuments.map(c => c.targetFormat.toUpperCase()).join(', ');
  }

  cancelEdit(): void {
    this.resetForm();
    this.message = '';
    this.errorMessage = '';
  }

  private resetForm(): void {
    this.editingDocumentId = null;

    this.newDocument = {
      id: 0,
      title: '',
      format: ''
    };

    this.selectedFile = null;
    this.inferredFormat = '';
  }

  viewDocument(document: Document): void {
    this.selectedDocument = document;
  }

  ngOnDestroy(): void {
    clearInterval(this._timer);
  }

  toggleDarkMode() {
    const html = document.documentElement;
    var colorMode : string = "";
    if (window.localStorage.getItem('darkMode') == 'dark') {
      html.setAttribute('data-bs-theme', 'light');
      colorMode = 'light';
    }
    else {
      html.setAttribute('data-bs-theme', 'dark');
      colorMode = 'dark';
    }
    window.localStorage.setItem('darkMode', colorMode);
  }

  isDark() : boolean {
    if (window.localStorage.getItem('darkMode') == 'dark') return true;
    return false;
  }
}
