namespace LocalRag.Application;

public static class ErrorText
{
    /// <summary>Plain words for a warning about a document that could be read, or null when it does not matter to the user.</summary>
    public static string? Note(string code, int count) => code switch
    {
        "page_without_text" => count == 1 ? "1 page has no text" : $"{count} pages have no text",
        "text_missing" => count == 1 ? "1 page may be incomplete" : $"{count} pages may be incomplete",
        "ocr_uncertain" => count == 1 ? "1 page was hard to read" : $"{count} pages were hard to read",
        "formula_without_value" => "some formulas have no saved result",
        "hidden_sheet_skipped" => "hidden sheets were skipped",
        "partly_parsed" => "some pages could not be read",
        "table_too_large" => "only the first million cells were read",
        _ => null,
    };

    /// <summary>Plain words for an error code.</summary>
    public static string Explain(string code) => code switch
    {
        "archive_bomb" or "archive_too_many_entries" => "the file expands to an unsafe size",
        "corrupt_file" or "parse_failed" => "the file is damaged or could not be read",
        "legacy_office" => "this is an old Office format; save it as DOCX, XLSX, or PPTX first",
        "table_too_large" => "the table is too large",
        "filter_matches_nothing" => "no documents match the filters",
        "unknown_file_type" => "that file type cannot be used as a filter",
        "key_missing" => "the keys could not be read from the Keychain; run './rag start'",
        "memory_low" => "this Mac is short of memory",
        "service_unavailable" => "a local service is not running; run './rag start'",
        "answering_model_unavailable" => "the answering model is not running; run './rag start' in the project folder",
        "embedding_model_unavailable" => "the embedding model is not running; run './rag start' in the project folder",
        "reranking_model_unavailable" => "the reranking model is not running; run './rag start' in the project folder",
        "search_index_unavailable" => "the search index is not running; run './rag start' in the project folder",
        "embedding_model_changed" => "the embedding model in the settings does not match the index",
        "evaluation_set_invalid" => "the question file is not valid",
        "evaluation_set_not_found" => "there is no question set with that name",
        "empty_file" => "the file is empty",
        "encrypted_file" => "the file is password protected",
        "no_text_found" => "no text was found, not even with text recognition",
        "question_too_long" => "the question is too long",
        "timeout" => "parsing took too long",
        "type_mismatch" => "the content does not match the file extension",
        "reranker_output_wrong" => "the reranking model gave an unusable result",
        "unknown_reranker" => "the reranker in the settings does not exist",
        "unknown_collection" => "there is no collection with that name",
        "answer_empty" => "the answering model gave no answer; try again, and restart its server if this keeps happening",
        "app_running" => "LocalRag is running; stop it first with './rag stop'",
        "backup_damaged" => "the backup is damaged or incomplete",
        "backup_exists" => "there is already a file with that name",
        "backup_inside_library" => "a backup cannot be saved inside the library; choose another folder",
        "backup_library_busy" => "documents are being deleted right now; try again in a minute",
        "backup_not_found" => "there is no file with that name",
        "backup_not_recognised" => "that file is not a LocalRag backup",
        "backup_password_short" => "the password is too short",
        "backup_password_wrong" => "the password is wrong, or the backup is damaged",
        "backup_too_new" => "the backup was made by a newer version of LocalRag; update first",
        "disk_full" => "there is not enough free space on the disk",
        "collection_exists" => "there is already a collection with that name",
        "rebuild_running" => "the index is being rebuilt; try again when that is done",
        "folder_missing" => "the folder no longer exists",
        "folder_not_usable" => "that folder cannot be used",
        "file_too_large" => "the file is too large",
        "interrupted_repeatedly" => "processing was interrupted several times",
        "invalid_name" => "that name cannot be used",
        "unsupported" => "this file type is not supported yet",
        _ when code.StartsWith("unexpected_", StringComparison.Ordinal) => "a local service did not respond",
        _ => code.Replace('_', ' '),
    };
}
