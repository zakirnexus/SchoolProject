namespace SchoolProject.Services.Elasticsearch
{
    /// <summary>
    /// Synonym equivalence groups fed into Elasticsearch's synonym_graph
    /// token filter (see ElasticBulkIndexer.CreateIndexAsync), so that
    /// searching "mba" also matches documents containing "M.B.A." or
    /// "Master of Business Administration", and vice versa.
    ///
    /// IMPORTANT: these groups are written in already-tokenized form, not
    /// the raw punctuated form. Elasticsearch's standard tokenizer splits
    /// on periods, so "B.E." becomes the two tokens "b" and "e" before the
    /// synonym filter ever sees it -- writing "b.e" here (as one token)
    /// would never match anything. Each group is a comma-separated list of
    /// equivalent forms; any form in a group matches every other form in
    /// that same group (bidirectional), which is what the plain
    /// comma-separated synonym syntax means (as opposed to "a => b" for a
    /// one-directional mapping).
    ///
    /// This is a starting set covering the abbreviations mentioned when
    /// this file was scoped (MBA, B.E./B.Tech, PGDM, ICSE, CBSE) plus the
    /// most common adjacent degree abbreviations. Extend the list as real
    /// query logs surface more gaps -- this is meant to grow over time,
    /// not be exhaustive on day one.
    /// </summary>
    public static class SearchSynonyms
    {
        public static readonly string[] EquivalenceGroups =
        {
            // Management
            "mba, m b a, master of business administration",
            "pgdm, post graduate diploma in management",
            "bba, b b a, bachelor of business administration",
            "bms, b m s, bachelor of management studies",

            // Engineering
            "be, b e, btech, b tech, bachelor of engineering, bachelor of technology",
            "me, m e, mtech, m tech, master of engineering, master of technology",
            "mca, m c a, master of computer applications",
            "bca, b c a, bachelor of computer applications",

            // Commerce / Arts / Science
            "bcom, b com, bachelor of commerce",
            "mcom, m com, master of commerce",
            "bsc, b sc, bachelor of science",
            "msc, m sc, master of science",
            "ba, b a, bachelor of arts",
            "ma, m a, master of arts",

            // Law
            "llb, l l b, bachelor of laws",
            "llm, l l m, master of laws",

            // Medical / Dental
            "mbbs, m b b s, bachelor of medicine bachelor of surgery",
            "bds, b d s, bachelor of dental surgery",
            "md, doctor of medicine",
            "ms, master of surgery",

            // Doctoral
            "phd, ph d, doctor of philosophy",

            // School syllabi/boards
            "cbse, c b s e, central board of secondary education",
            "icse, i c s e, indian certificate of secondary education",
            "igcse, i g c s e, international general certificate of secondary education",
            "ib, international baccalaureate",
        };
    }
}
