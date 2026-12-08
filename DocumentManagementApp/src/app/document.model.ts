/*export class Document {
    id:number = 0;
    title:String = "";
    format:String = "";
}*/

export interface ConvertedDocument {
  id: number;
  documentId: number;
  targetFormat: string;
  minioObjectPath: string;
  fileSize: number;
  createdAt: string;
}

export interface Document {
    id: number;
    title: string;
    format: string;
    ocrText?: string;
    summary?: string;
    status?: string;    //"PENDING" | "OCR_DONE" | "SUMMARIZED" | "FAILED"
    convertedDocuments?: ConvertedDocument[];
}
