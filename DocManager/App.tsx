import React, { useState, useEffect, useRef } from 'react';
import {
  View,
  Text,
  FlatList,
  TouchableOpacity,
  TextInput,
  Modal,
  ActivityIndicator,
  StyleSheet,
  Alert,
  ScrollView,
} from 'react-native';
import { getDocumentAsync } from 'expo-document-picker';
import * as FileSystem from 'expo-file-system/legacy';
import * as Sharing from 'expo-sharing';

// Change to your computer's local IP (find with: ipconfig)
const API_URL = 'http://192.168.8.119:5000/api/documentmanagement';

interface ConvertedDocument {
  id: number;
  documentId: number;
  targetFormat: string;
  minioObjectPath: string;
  fileSize: number;
  createdAt: string;
}

interface Document {
  id: number;
  title: string;
  format: string;
  summary?: string;
  ocrText?: string;
  status?: string;
  convertedDocuments?: ConvertedDocument[];
}

const CONVERSION_MAP: Record<string, string[]> = {
  pdf: ['html'],
  docx: ['pdf', 'odt', 'html', 'txt'],
  odt: ['pdf', 'docx', 'html', 'txt'],
  html: ['pdf', 'docx', 'odt'],
  txt: ['pdf', 'docx', 'odt', 'html'],
};

const MIME_TYPES: Record<string, string> = {
  pdf: 'application/pdf',
  docx: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
  odt: 'application/vnd.oasis.opendocument.text',
  html: 'text/html',
  txt: 'text/plain',
};

function getFormats(doc: Document): string {
  if (!doc.convertedDocuments || doc.convertedDocuments.length === 0)
    return doc.format;
  return doc.format + ', ' + doc.convertedDocuments.map(c => c.targetFormat.toUpperCase()).join(', ');
}

function getAvailableConversions(doc: Document): string[] {
  return CONVERSION_MAP[doc.format?.toLowerCase()] ?? [];
}

export default function App() {
  const [documents, setDocuments] = useState<Document[]>([]);
  const [loading, setLoading] = useState(true);
  const [title, setTitle] = useState('');
  const [uploading, setUploading] = useState(false);
  const [selectedDoc, setSelectedDoc] = useState<Document | null>(null);

  const [editingDoc, setEditingDoc] = useState<Document | null>(null);
  const [editTitle, setEditTitle] = useState('');
  const [editFormat, setEditFormat] = useState('');

  const [showConvert, setShowConvert] = useState(false);
  const [converting, setConverting] = useState(false);
  const [downloading, setDownloading] = useState(false);

  const fetchDocuments = async () => {
    try {
      const res = await fetch(API_URL);
      const data = await res.json();
      setDocuments(data);
    } catch (e) {
      console.error('Failed to fetch documents', e);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchDocuments();
    const interval = setInterval(fetchDocuments, 5000);
    return () => clearInterval(interval);
  }, []);

  const uploadDocument = async (fileUri: string, fileName: string) => {
    if (!title.trim()) {
      Alert.alert('Error', 'Please enter a title.');
      return;
    }

    setUploading(true);
    try {
      const ext = fileName.split('.').pop()?.toLowerCase() ?? 'pdf';
      const formData = new FormData();
      formData.append('title', title);
      //formData.append('format', fileName.split('.').pop()?.toUpperCase() ?? 'PDF');
      formData.append('format', ext.toUpperCase());
      formData.append('file', {
        uri: fileUri,
        name: fileName,
        //type: 'application/pdf',
        type: MIME_TYPES[ext] ?? 'application/octet-stream',
      } as any);

      const res = await fetch(API_URL, {
        method: 'POST',
        body: formData,
      });

      if (res.ok) {
        setTitle('');
        fetchDocuments();
        Alert.alert('Success', 'Document uploaded!');
      } else {
        const err = await res.json();
        Alert.alert('Error', err.error ?? 'Upload failed.');
      }
    } catch (e: any) {
      Alert.alert('Error', e.message);
    } finally {
      setUploading(false);
    }
  };

  const pickAndUpload = async () => {
    const result = await getDocumentAsync({ type: [
        'application/pdf',
        'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
        'application/vnd.oasis.opendocument.text',
        'text/html',
        'text/plain',
      ],
    });
    if (!result.canceled && result.assets.length > 0) {
      await uploadDocument(result.assets[0].uri, result.assets[0].name);
    }
  };

  const deleteDocument = async (doc: Document) => {
    Alert.alert('Delete', `Delete "${doc.title}"?`, [
      { text: 'Cancel', style: 'cancel' },
      {
        text: 'Delete',
        style: 'destructive',
        onPress: async () => {
          try {
            await fetch(`${API_URL}/${doc.id}`, { method: 'DELETE' });
            fetchDocuments();
          } catch (e: any) {
            Alert.alert('Error', e.message);
          }
        },
      },
    ]);
  };

  const startEdit = (doc: Document) => {
    setEditingDoc(doc);
    setEditTitle(doc.title);
    setEditFormat(doc.format);
  };

  const saveEdit = async () => {
    if (!editingDoc || !editTitle.trim()) {
      Alert.alert('Error', 'Title cannot be empty.');
      return;
    }

    try {
      const res = await fetch(`${API_URL}/${editingDoc.id}`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          ...editingDoc,
          title: editTitle,
          format: editFormat,
        }),
      });

      if (res.ok || res.status === 204) {
        setEditingDoc(null);
        fetchDocuments();
      } else {
        Alert.alert('Error', 'Could not update document.');
      }
    } catch (e: any) {
      Alert.alert('Error', e.message);
    }
  };

  const startConvert = (doc: Document) => {
    setSelectedDoc(doc);
    setShowConvert(true);
  };

  const convertTo = async (targetFormat: string) => {
    if (!selectedDoc) return;
    setConverting(true);
    try {
      const res = await fetch(`${API_URL}/${selectedDoc.id}/convert`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ targetFormat }),
      });

      if (res.ok || res.status === 202) {
        Alert.alert('Success', `Conversion to ${targetFormat.toUpperCase()} started!`);
        setShowConvert(false);
        setTimeout(fetchDocuments, 5000);
      } else {
        const err = await res.json();
        Alert.alert('Error', err.error ?? 'Conversion failed.');
      }
    } catch (e: any) {
      Alert.alert('Error', e.message);
    } finally {
      setConverting(false);
    }
  };

  const downloadFile = async (url: string, fileName: string) => {
    setDownloading(true);
    try {
      const res = await fetch(url);
      if (!res.ok) throw new Error(`Server error: ${res.status}`);

      const arrayBuffer = await res.arrayBuffer();
      /*const base64 = btoa(String.fromCharCode(...new Uint8Array(arrayBuffer)));
      const fileUri = FileSystem.documentDirectory + fileName;

      await FileSystem.writeAsStringAsync(fileUri, base64, {
        encoding: FileSystem.EncodingType.Base64,
      });*/

      const bytes = new Uint8Array(arrayBuffer);

      // Chunked Konvertierung (vermeidet Stack Overflow)
      let binary = '';
      const chunkSize = 8192;
      for (let i = 0; i < bytes.length; i += chunkSize) {
        const chunk = bytes.subarray(i, i + chunkSize);
        binary += String.fromCharCode.apply(null, chunk as unknown as number[]);
      }
      const base64 = btoa(binary);

      const fileUri = FileSystem.documentDirectory + fileName;
      await FileSystem.writeAsStringAsync(fileUri, base64, {
        encoding: FileSystem.EncodingType.Base64,
      });

      if (await Sharing.isAvailableAsync()) {
        await Sharing.shareAsync(fileUri, {
          mimeType: MIME_TYPES[fileName.split('.').pop()?.toLowerCase() ?? ''] ?? 'application/octet-stream',
          dialogTitle: 'Share file',
        });
      } else {
        Alert.alert('Saved', `File saved to: ${fileUri}`);
      }
    } catch (e: any) {
      Alert.alert('Error', e.message);
    } finally {
      setDownloading(false);
    }
  };

  const downloadOriginal = (doc: Document) => {
    downloadFile(
      `${API_URL}/${doc.id}/download-original`,
      `${doc.title}.${doc.format.toLowerCase()}`
    );
  };

  const downloadConverted = (doc: Document, format: string) => {
    downloadFile(
      `${API_URL}/${doc.id}/download/${format}`,
      `${doc.title}.${format}`
    );
  };

  const renderDoc = ({ item }: { item: Document }) => (
    <TouchableOpacity style={styles.card} onPress={() => setSelectedDoc(item)}>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between' }}>
        <Text style={styles.cardTitle}>{item.title}</Text>
        <View style={{ flexDirection: 'row', gap: 12 }}>
          <TouchableOpacity onPress={() => startEdit(item)}>
            <Text style={{ color: '#1976d2', fontWeight: 'bold' }}>✎</Text>
          </TouchableOpacity>
          <TouchableOpacity onPress={() => deleteDocument(item)}>
            <Text style={{ color: '#dc3545', fontWeight: 'bold' }}>✕</Text>
          </TouchableOpacity>
        </View>
      </View>
      <Text style={styles.cardMeta}>
        {getFormats(item)} · {item.status ?? 'PENDING'}
      </Text>
      {item.summary && (
        <Text style={styles.cardSummary} numberOfLines={2}>
          {item.summary}
        </Text>
      )}
    </TouchableOpacity>
  );

  return (
    <View style={styles.container}>
      <Text style={styles.header}>Document Manager</Text>

      {/* Upload form */}
      <View style={styles.uploadBox}>
        <TextInput
          style={styles.input}
          placeholder="Document title"
          value={title}
          onChangeText={setTitle}
        />
        {/* Use expo-document-picker for file selection */}
        <TouchableOpacity
          style={styles.uploadBtn}
          disabled={uploading}
          onPress={pickAndUpload}
        >
          {uploading ? (
            <ActivityIndicator color="#fff" />
          ) : (
            <Text style={styles.uploadBtnText}>Upload Document</Text>
          )}
        </TouchableOpacity>
        {/* Hidden file picker — replaced by expo-document-picker */}
      </View>

      {/* Document list */}
      {loading ? (
        <ActivityIndicator size="large" style={{ marginTop: 40 }} />
      ) : (
        <FlatList
          data={documents}
          keyExtractor={(item) => String(item.id)}
          renderItem={renderDoc}
          contentContainerStyle={{ padding: 16 }}
        />
      )}

      {/* Detail modal */}
      <Modal
        visible={selectedDoc !== null}
        transparent
        animationType="slide"
        onRequestClose={() => setSelectedDoc(null)}
      >
        <View style={styles.modalOverlay}>
          { selectedDoc && (
            <ScrollView style={styles.modalContent} contentContainerStyle={{ padding: 24, gap: 12 }}>
              <Text style={styles.modalTitle}>{selectedDoc?.title}</Text>
              <Text style={styles.modalMeta}>
                {selectedDoc?.format} · {selectedDoc?.status}
              </Text>

              {selectedDoc?.summary ? (
                <View style={styles.summaryBox}>
                  <Text style={styles.summaryLabel}>AI Summary</Text>
                  <Text>{selectedDoc.summary}</Text>
                </View>
              ) : (
                <Text style={styles.hint}>No summary yet...</Text>
              )}

              {selectedDoc?.ocrText && (
                <Text style={styles.ocrText} numberOfLines={20}>
                  {selectedDoc.ocrText}
                </Text>
              )}

              {/* Download-Buttons */}
              <View style={styles.downloadSection}>
                <Text style={styles.downloadLabel}>Available Formats:</Text>

                <TouchableOpacity
                  style={styles.downloadBtn}
                  disabled={downloading}
                  onPress={() => downloadOriginal(selectedDoc!)}
                >
                  {downloading ? <ActivityIndicator color="#fff" /> : (
                    <Text style={styles.downloadBtnText}>⬇ {selectedDoc!.format.toUpperCase()} (Original)</Text>
                  )}
                </TouchableOpacity>

                {selectedDoc?.convertedDocuments?.map(conv => (
                  <TouchableOpacity
                    key={conv.id}
                    style={styles.downloadBtn}
                    disabled={downloading}
                    onPress={() => downloadConverted(selectedDoc!, conv.targetFormat)}
                  >
                    <Text style={styles.downloadBtnText}>⬇ {conv.targetFormat.toUpperCase()}</Text>
                  </TouchableOpacity>
                ))}
              </View>

              {/* Convert-Button */}
              <TouchableOpacity
                style={styles.convertBtn}
                onPress={() => setShowConvert(true)}
              >
                <Text style={styles.convertBtnText}>Convert Document</Text>
              </TouchableOpacity>

              <TouchableOpacity
                style={styles.closeBtn}
                onPress={() => setSelectedDoc(null)}
              >
                <Text style={styles.closeBtnText}>Close</Text>
              </TouchableOpacity>
            </ScrollView>
          )}
        </View>
      </Modal>

      {/* Convert Modal */}
      <Modal
        visible={showConvert}
        transparent
        animationType="fade"
        onRequestClose={() => setShowConvert(false)}
      >
        <View style={styles.modalOverlay}>
          { selectedDoc && (
            <View style={{ ...styles.modalContent, padding: 24, gap: 12 }}>
              <Text style={styles.modalTitle}>
                Convert {selectedDoc?.format} to:
              </Text>

              {getAvailableConversions(selectedDoc!).length === 0 ? (
                <Text style={styles.hint}>No conversions available for this format.</Text>
              ) : (
                getAvailableConversions(selectedDoc!).map(fmt => (
                  <TouchableOpacity
                    key={fmt}
                    style={styles.convertOptionBtn}
                    disabled={converting}
                    onPress={() => convertTo(fmt)}
                  >
                    {converting ? <ActivityIndicator color="#fff" /> : (
                      <Text style={styles.convertOptionText}>{fmt.toUpperCase()}</Text>
                    )}
                  </TouchableOpacity>
                ))
              )}

              <TouchableOpacity
                style={{ ...styles.closeBtn, backgroundColor: '#6c757d' }}
                onPress={() => setShowConvert(false)}
              >
                <Text style={styles.closeBtnText}>Cancel</Text>
              </TouchableOpacity>
            </View>
          )}
        </View>
      </Modal>

      {/* Edit Modal */}
      <Modal
        visible={editingDoc !== null}
        transparent
        animationType="slide"
        onRequestClose={() => setEditingDoc(null)}
      >
        <View style={styles.modalOverlay}>
          <ScrollView
            style={styles.modalContent}
            contentContainerStyle={{ padding: 24, gap: 12 }}
          >
            <Text style={styles.modalTitle}>Edit Document</Text>

            <Text style={{ fontWeight: 'bold', marginTop: 8 }}>Title</Text>
            <TextInput
              style={styles.input}
              value={editTitle}
              onChangeText={setEditTitle}
            />

            <Text style={{ fontWeight: 'bold' }}>Format</Text>
            <TextInput
              style={styles.input}
              value={editFormat}
              onChangeText={setEditFormat}
            />

            <View style={{ flexDirection: 'row', gap: 10, marginTop: 8 }}>
              <TouchableOpacity
                style={{ ...styles.closeBtn, flex: 1, backgroundColor: '#6c757d' }}
                onPress={() => setEditingDoc(null)}
              >
                <Text style={styles.closeBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={{ ...styles.closeBtn, flex: 1 }}
                onPress={saveEdit}
              >
                <Text style={styles.closeBtnText}>Save</Text>
              </TouchableOpacity>
            </View>
          </ScrollView>
        </View>
      </Modal>
    </View>
  );
}

const styles = StyleSheet.create({
  container: { flex: 1, backgroundColor: '#f5f5f5' },
  header: { fontSize: 24, fontWeight: 'bold', padding: 20, color: '#333' },
  uploadBox: { padding: 16, backgroundColor: '#fff', margin: 16, borderRadius: 12, gap: 10 },
  input: { padding: 12, borderWidth: 1, borderColor: '#ddd', borderRadius: 8, fontSize: 16 },
  uploadBtn: { backgroundColor: '#1976d2', padding: 14, borderRadius: 8, alignItems: 'center' },
  uploadBtnText: { color: '#fff', fontSize: 16, fontWeight: '600' },
  card: { backgroundColor: '#fff', margin: 8, padding: 16, borderRadius: 10, gap: 4 },
  cardTitle: { fontSize: 16, fontWeight: '600' },
  cardMeta: { fontSize: 13, color: '#888' },
  cardSummary: { fontSize: 14, color: '#555', marginTop: 4 },
  modalOverlay: { flex: 1, backgroundColor: 'rgba(0,0,0,0.5)', justifyContent: 'center', padding: 20 },
  modalContent: { backgroundColor: '#fff', borderRadius: 16, maxHeight: '85%' },
  modalTitle: { fontSize: 20, fontWeight: 'bold' },
  modalMeta: { fontSize: 14, color: '#888' },
  summaryBox: { backgroundColor: '#e8f4fd', padding: 16, borderRadius: 8, gap: 8 },
  summaryLabel: { fontWeight: 'bold', fontSize: 14 },
  ocrText: { fontSize: 13, color: '#666', marginTop: 8 },
  hint: { color: '#999', fontStyle: 'italic' },
  closeBtn: { backgroundColor: '#1976d2', padding: 12, borderRadius: 8, alignItems: 'center', marginTop: 8 },
  closeBtnText: { color: '#fff', fontWeight: '600' },
  downloadSection: { marginTop: 12, gap: 8 },
  downloadLabel: { fontWeight: 'bold', fontSize: 14, marginBottom: 4 },
  downloadBtn: { backgroundColor: '#28a745', padding: 12, borderRadius: 8, alignItems: 'center' },
  downloadBtnText: { color: '#fff', fontWeight: '600', fontSize: 14 },
  convertBtn: { backgroundColor: '#fd7e14', padding: 12, borderRadius: 8, alignItems: 'center', marginTop: 8 },
  convertBtnText: { color: '#fff', fontWeight: '600', fontSize: 14 },
  convertOptionBtn: { backgroundColor: '#1976d2', padding: 12, borderRadius: 8, alignItems: 'center' },
  convertOptionText: { color: '#fff', fontWeight: '600', fontSize: 14 },
});
